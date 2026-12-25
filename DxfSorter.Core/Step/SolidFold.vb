Imports System.Globalization
Imports DxfSorter.Bending

Namespace StepImport

    ''' <summary>STEP-mudeli painutamine 3D-s sammhaaval (1.24.0, kasutaja 23.12.2026: "painutamise simulatsioon ei näita enam
    ''' detaili"). Mitmes suunas painutatud STEP-detailil (karp, kandik, hargnev detail, aknasse lõigatud lapatsid) ei olnud
    ''' simulatsiooni üldse: pingi simulatsioon töötab ainult profiilil. Siin liigutatakse mudeli enda pindu: iga äär on jäik keha,
    ''' iga paine silindriline riba. Painde olek on osa 0…1 lõppnurgast: riba on nurgani θ kaarel (sama raadius mis mudelis) ja
    ''' sealt edasi sirge, kaugem äär pöördub ümber painde telje ja nihkub sirge osa pikkuse võrra. Osa 1 = mudel täpselt nii, nagu
    ''' failis; kõik 0 = lame leht. Kokkupõrkeid tööriistade ja pingiga see ei kontrolli ja mõõte siit ei võeta (lahtilaotus ja
    ''' mahaarvamised tulevad endiselt Unfolder-ist): see näitab painutamise järjekorda.</summary>
    Public NotInheritable Class SolidFold
        ' Neutraalkiu tegur sirge osa pikkuseks (sama mis joonise voltimisel, BentModelBuilder.KFactor).
        Private Const NeutralFactor As Double = 0.45
        ' Lubatud vahe tipu sidumisel (mm).
        Private Const Slack As Double = 0.05

        Private Structure Pose
            ' x' = R·x + T; R ridade kaupa.
            Public R As Double()
            Public T As V3

            Public Shared Function Identity() As Pose
                Return New Pose With {.R = {1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0}, .T = New V3(0, 0, 0)}
            End Function

            Public Function Turn(v As V3) As V3
                Return New V3(R(0) * v.X + R(1) * v.Y + R(2) * v.Z, R(3) * v.X + R(4) * v.Y + R(5) * v.Z, R(6) * v.X + R(7) * v.Y + R(8) * v.Z)
            End Function

            Public Function Map(p As V3) As V3
                Return Turn(p) + T
            End Function

            ' Esmalt inner, siis see.
            Public Function After(inner As Pose) As Pose
                Dim m(8) As Double
                For i = 0 To 2
                    For j = 0 To 2
                        m(i * 3 + j) = R(i * 3) * inner.R(j) + R(i * 3 + 1) * inner.R(3 + j) + R(i * 3 + 2) * inner.R(6 + j)
                    Next
                Next
                Return New Pose With {.R = m, .T = Map(inner.T)}
            End Function
        End Structure

        Private NotInheritable Class BendLink
            Public Bend As SheetBend
            ' Äär, mille küljes paine on (juure poolne), ja selle külje number paindel.
            Public Parent As Integer = -1
            Public NearSide As Integer
            Public Total As Double
            Public NeutralRadius As Double
            Public TurnSign As Double
            Public NearRadial As V3
        End Class

        Private Structure Corner
            ' Bend < 0: äär Body; muidu paine Bend (nurk Alpha lähemast küljest, kaugus teljest Radius, koht teljel Axial).
            Public Body As Integer
            Public Bend As Integer
            Public P As V3
            Public N As V3
            Public Alpha As Double
            Public Radius As Double
            Public Axial As Double
        End Structure

        Private NotInheritable Class FacePatch
            Public Corners As Corner()
            Public HasCornerNormals As Boolean
            Public EdgeMask As Integer
            Public Side As SByte
            ' Painde number, kui kõik nurgad on samal paindel; muidu −1.
            Public BendTag As Integer = -1
        End Class

        Private ReadOnly links As New List(Of BendLink)
        ' Ääre asend: vanema ääre asend ja (kui on) paine nende vahel.
        Private ReadOnly parentOf As Integer()
        Private ReadOnly linkOf As Integer()
        Private ReadOnly visitOrder As New List(Of Integer)
        Private ReadOnly patches As New List(Of FacePatch)
        Private ReadOnly rootOrigin As V3
        Private ReadOnly rootNormal As V3
        Private ReadOnly thickness As Double

        ''' <summary>Mudeli painete arv (osade massiivi pikkus, SheetBend.Index järgi).</summary>
        Public ReadOnly Property BendCount As Integer
        ''' <summary>Pindade nelinurkade arv.</summary>
        Public ReadOnly Property QuadCount As Integer
            Get
                Return patches.Count
            End Get
        End Property
        ''' <summary>Suurim kõrvalekalle tasapinnast, kui kõik painded on sirged (mm): kontroll, et kõik osad on õige ääre või painde küljes.</summary>
        Public ReadOnly Property FlatError As Double
            Get
                Return flatDeviation
            End Get
        End Property
        Private flatDeviation As Double

        Private Sub New(model As SheetMetalModel)
            BendCount = If(model.Bends.Count = 0, 0, model.Bends.Max(Function(b) b.Index) + 1)
            thickness = model.Thickness
            ReDim parentOf(model.Flanges.Count - 1)
            ReDim linkOf(model.Flanges.Count - 1)
            Dim root = model.Flanges.OrderByDescending(Function(f) f.Area).First()
            rootOrigin = root.Face.Frame.Origin
            rootNormal = root.Normal
        End Sub

        Private Shared Function Num(value As Double) As String
            Return value.ToString("0.##", CultureInfo.InvariantCulture)
        End Function

        ''' <summary>Seob mudeli pinnad äärte ja painetega. Nothing ja problem, kui seda detaili ei saa sammhaaval näidata.</summary>
        Public Shared Function Create(model As SheetMetalModel, ByRef problem As String) As SolidFold
            problem = ""
            If model Is Nothing OrElse model.Solid Is Nothing OrElse model.Flanges.Count = 0 OrElse model.Bends.Count = 0 OrElse Not (model.Thickness > 0) Then
                problem = "mudelis ei ole paindeid."
                Return Nothing
            End If
            Dim fold As New SolidFold(model)
            Dim flanges = model.Flanges
            Dim position As New Dictionary(Of SheetFlange, Integer)
            For i = 0 To flanges.Count - 1
                position(flanges(i)) = i
                fold.parentOf(i) = -2
                fold.linkOf(i) = -1
            Next
            ' Äärte puu suurimast äärest alates, sama läbikäik mis lahtilaotusel (Unfolder.Unfold).
            Dim rootIndex = position(flanges.OrderByDescending(Function(f) f.Area).First())
            fold.parentOf(rootIndex) = -1
            fold.visitOrder.Add(rootIndex)
            Dim linkAt As New Dictionary(Of SheetBend, Integer)
            Dim queue As New Queue(Of Integer)
            queue.Enqueue(rootIndex)
            While queue.Count > 0
                Dim here = queue.Dequeue()
                For Each bend In flanges(here).Bends
                    If linkAt.ContainsKey(bend) Then Continue For
                    Dim side = If(bend.Sides(0).Flanges.Contains(flanges(here)), 0, 1)
                    Dim total = bend.Angle * Math.PI / 180
                    Dim link As New BendLink With {.Bend = bend, .Parent = here, .NearSide = side, .Total = total, .NeutralRadius = bend.InnerRadius + NeutralFactor * model.Thickness,
                        .TurnSign = If(side = 0, bend.Turn, -bend.Turn), .NearRadial = bend.Sides(side).Radial}
                    linkAt(bend) = fold.links.Count
                    fold.links.Add(link)
                    For sideIndex = 0 To 1
                        For Each other In bend.Sides(sideIndex).Flanges
                            Dim otherIndex = position(other)
                            If fold.parentOf(otherIndex) <> -2 Then Continue For
                            fold.parentOf(otherIndex) = here
                            fold.linkOf(otherIndex) = If(sideIndex = side, -1, fold.links.Count - 1)
                            fold.visitOrder.Add(otherIndex)
                            queue.Enqueue(otherIndex)
                        Next
                    Next
                Next
            End While
            If fold.parentOf.Any(Function(parent) parent = -2) Then
                problem = "kõik detaili osad ei ole painetega põhiosa küljes."
                Return Nothing
            End If

            ' Pinnad: võrk koos lähtetahuga.
            Dim faceOfQuad As New List(Of BrepFace)
            Dim view = StepMesh.BuildSheet(model, faceOfQuad)
            If view.Quads.Count = 0 OrElse faceOfQuad.Count <> view.Quads.Count Then
                problem = "mudeli pindu ei saanud 3D-s näidata."
                Return Nothing
            End If
            Dim flangeOfFace As New Dictionary(Of BrepFace, Integer)
            For i = 0 To flanges.Count - 1
                flangeOfFace(flanges(i).Face) = i
            Next
            Dim linkOfFace As New Dictionary(Of BrepFace, Integer)
            For Each entry In linkAt
                For Each bendFace In entry.Key.Faces
                    linkOfFace(bendFace) = entry.Value
                Next
            Next
            ' Iga ääre pind tasapinnas (nelinurgad ääre teljestikus) teiste pindade tippude sidumiseks.
            Dim axisU(flanges.Count - 1) As V3, axisV(flanges.Count - 1) As V3
            Dim regions(flanges.Count - 1) As List(Of Double())
            For i = 0 To flanges.Count - 1
                axisU(i) = flanges(i).Face.Frame.X
                axisV(i) = flanges(i).Normal.Cross(axisU(i))
                regions(i) = New List(Of Double())
            Next
            For q = 0 To view.Quads.Count - 1
                Dim owner As Integer
                If Not flangeOfFace.TryGetValue(faceOfQuad(q), owner) Then Continue For
                Dim origin = flanges(owner).Face.Frame.Origin
                Dim flat As New List(Of Double)
                For Each cornerPoint In view.Quads(q).Corners
                    Dim d = New V3(cornerPoint.X, cornerPoint.Y, cornerPoint.Z) - origin
                    flat.Add(d.Dot(axisU(owner)))
                    flat.Add(d.Dot(axisV(owner)))
                Next
                regions(owner).Add(flat.ToArray())
            Next

            Dim unbound = 0
            For q = 0 To view.Quads.Count - 1
                Dim quad = view.Quads(q)
                Dim face = faceOfQuad(q)
                Dim patch As New FacePatch With {.EdgeMask = quad.EdgeMask, .Side = quad.Side, .HasCornerNormals = quad.CornerNormals IsNot Nothing, .Corners = New Corner(quad.Corners.Length - 1) {}}
                Dim knownFlange = -1, knownLink = -1
                If Not flangeOfFace.TryGetValue(face, knownFlange) Then knownFlange = -1
                If Not linkOfFace.TryGetValue(face, knownLink) Then knownLink = -1
                For c = 0 To quad.Corners.Length - 1
                    Dim p = New V3(quad.Corners(c).X, quad.Corners(c).Y, quad.Corners(c).Z)
                    Dim normalSource = If(quad.CornerNormals IsNot Nothing, quad.CornerNormals(c), quad.Normal)
                    Dim item As New Corner With {.P = p, .N = New V3(normalSource.X, normalSource.Y, normalSource.Z), .Body = -1, .Bend = -1}
                    If knownFlange >= 0 Then
                        item.Body = knownFlange
                    ElseIf knownLink >= 0 Then
                        fold.BindToBend(item, knownLink)
                    Else
                        ' Muu tahk (lehe teine pool, lõikeserv, ava sein, nurgapind): lähim keha. Paine = tipp on riba sees (kaugus
                        ' teljest, nurk, koht teljel); äär = tipp on ääre paksuse sees ja ääre pinna kohal. Kaugus 0 = täpselt sees.
                        Dim bestLink = -1, bestFlange = -1, bestMiss = Double.MaxValue
                        For linkIndex = 0 To fold.links.Count - 1
                            Dim miss = fold.BendMiss(p, linkIndex)
                            If miss < bestMiss Then
                                bestMiss = miss
                                bestLink = linkIndex
                            End If
                        Next
                        If bestMiss > Slack Then
                            Dim quadNormal = New V3(quad.Normal.X, quad.Normal.Y, quad.Normal.Z)
                            For i = 0 To flanges.Count - 1
                                Dim d = p - flanges(i).Face.Frame.Origin
                                Dim depth = d.Dot(flanges(i).Normal)
                                Dim miss = Math.Max(0, Math.Max(depth, -model.Thickness - depth))
                                If miss >= bestMiss Then Continue For
                                ' Ääre pinnaga rööpne tasane tahk on kas sama pool (sügavus 0, normaal sama) või lehe teine pool
                                ' (sügavus −paksus, normaal vastupidi); muidu on see teise ääre tahk samal tasapinnal (nt kinnipressitud tagasipööre).
                                If quad.CornerNormals Is Nothing Then
                                    Dim facing = quadNormal.Dot(flanges(i).Normal)
                                    If facing > 0.99 AndAlso depth < -Slack Then Continue For
                                    If facing < -0.99 AndAlso depth > -model.Thickness + Slack Then Continue For
                                End If
                                miss += RegionDistance(regions(i), d.Dot(axisU(i)), d.Dot(axisV(i)))
                                If miss < bestMiss Then
                                    bestMiss = miss
                                    bestFlange = i
                                    bestLink = -1
                                End If
                            Next
                        End If
                        If bestMiss > Math.Max(1.0, Math.Max(2 * model.Thickness, model.EdgeBreak + 0.5)) Then
                            unbound += 1
                            item.Body = rootIndex
                        ElseIf bestLink >= 0 Then
                            fold.BindToBend(item, bestLink)
                        Else
                            item.Body = bestFlange
                        End If
                    End If
                    patch.Corners(c) = item
                Next
                Dim firstBend = patch.Corners(0).Bend
                If firstBend >= 0 AndAlso patch.Corners.All(Function(one) one.Bend = firstBend) Then patch.BendTag = fold.links(firstBend).Bend.Index
                fold.patches.Add(patch)
            Next
            If unbound > 0 Then
                problem = "mudeli pindu ei õnnestunud äärte ja painetega siduda (" & unbound.ToString(CultureInfo.InvariantCulture) & " tippu)."
                Return Nothing
            End If
            ' Kontroll: sirgeks laotatuna peab kogu detail olema põhiääre paksuse sees.
            fold.flatDeviation = fold.Flatness(New Double(fold.BendCount - 1) {})
            If fold.FlatError > Math.Max(0.15, 0.05 * model.Thickness) Then
                problem = "sirgeks laotatud mudel ei jää tasapinda (" & Num(fold.FlatError) & " mm): detaili ehitust ei osata sammhaaval näidata."
                Return Nothing
            End If
            Return fold
        End Function

        ' Kui kaugel (mm) on punkt painde ribast: kaugus teljest, nurk ja koht teljel; 0 = riba sees.
        Private Function BendMiss(p As V3, linkIndex As Integer) As Double
            Dim link = links(linkIndex)
            Dim bend = link.Bend
            Dim d = p - bend.AxisPoint
            Dim axial = d.Dot(bend.AxisDirection)
            Dim radius = (d - bend.AxisDirection * axial).Length
            Dim angle = bend.AngleOf(p)
            Dim miss = Math.Max(0, Math.Max(bend.InnerRadius - radius, radius - bend.InnerRadius - thickness))
            miss += Math.Max(0, Math.Max(-angle, angle - link.Total)) * Math.Max(radius, 0.5)
            Dim along = Double.MaxValue
            For Each part In bend.Segments
                along = Math.Min(along, Math.Max(0, Math.Max(part.Min - axial, axial - part.Max)))
            Next
            Return miss + If(along = Double.MaxValue, 0, along)
        End Function

        ' Seob tipu painde ribaga: nurk lähemast küljest, kaugus teljest ja koht teljel.
        Private Sub BindToBend(ByRef item As Corner, linkIndex As Integer)
            Dim link = links(linkIndex)
            Dim bend = link.Bend
            Dim d = item.P - bend.AxisPoint
            Dim axial = d.Dot(bend.AxisDirection)
            Dim angle = Math.Min(Math.Max(bend.AngleOf(item.P), 0), link.Total)
            item.Bend = linkIndex
            item.Body = link.Parent
            item.Alpha = If(link.NearSide = 0, angle, link.Total - angle)
            item.Radius = (d - bend.AxisDirection * axial).Length
            item.Axial = axial
        End Sub

        ' Punkti kaugus ääre pinnast tasapinnas (0 = pinna kohal).
        Private Shared Function RegionDistance(region As List(Of Double()), x As Double, y As Double) As Double
            Dim best = Double.MaxValue
            For Each shape In region
                Dim count = shape.Length \ 2
                Dim area = 0.0
                For i = 0 To count - 1
                    Dim j = (i + 1) Mod count
                    area += shape(2 * i) * shape(2 * j + 1) - shape(2 * j) * shape(2 * i + 1)
                Next
                Dim inside = Math.Abs(area) > 0.000000001
                Dim nearest = Double.MaxValue
                For i = 0 To count - 1
                    Dim j = (i + 1) Mod count
                    Dim ax = shape(2 * i), ay = shape(2 * i + 1), bx = shape(2 * j), by = shape(2 * j + 1)
                    Dim ex = bx - ax, ey = by - ay
                    Dim lengthSquared = ex * ex + ey * ey
                    If lengthSquared < 0.000000000001 Then Continue For
                    Dim cross = ex * (y - ay) - ey * (x - ax)
                    If cross * Math.Sign(area) < -0.000001 Then inside = False
                    Dim t = Math.Max(0.0, Math.Min(1.0, ((x - ax) * ex + (y - ay) * ey) / lengthSquared))
                    Dim px = ax + t * ex - x, py = ay + t * ey - y
                    nearest = Math.Min(nearest, Math.Sqrt(px * px + py * py))
                Next
                If inside Then Return 0
                best = Math.Min(best, nearest)
            Next
            Return best
        End Function

        ' Painde teisend lähema külje teljestikus: kaugem pool nurga θ juures.
        Private Shared Function FarPose(link As BendLink, theta As Double) As Pose
            Dim axis = link.Bend.AxisDirection
            Dim remaining = link.Total - theta
            Dim angle = -link.TurnSign * remaining
            Dim ex = New V3(1, 0, 0).Rotate(axis, angle), ey = New V3(0, 1, 0).Rotate(axis, angle), ez = New V3(0, 0, 1).Rotate(axis, angle)
            Dim far As New Pose With {.R = {ex.X, ey.X, ez.X, ex.Y, ey.Y, ez.Y, ex.Z, ey.Z, ez.Z}, .T = New V3(0, 0, 0)}
            Dim radial = link.NearRadial.Rotate(axis, link.TurnSign * theta)
            Dim tangent = axis.Cross(radial) * link.TurnSign
            Dim centre = link.Bend.AxisPoint
            far.T = centre - far.Turn(centre) + tangent * (remaining * link.NeutralRadius)
            Return far
        End Function

        Private Function Thetas(fractions As IList(Of Double)) As Double()
            Dim result(links.Count - 1) As Double
            For i = 0 To links.Count - 1
                Dim index = links(i).Bend.Index
                Dim part = If(fractions Is Nothing OrElse index >= fractions.Count, 1.0, fractions(index))
                If Double.IsNaN(part) Then part = 1
                result(i) = Math.Min(Math.Max(part, 0), 1) * links(i).Total
            Next
            Return result
        End Function

        Private Function Poses(thetas As Double()) As Pose()
            Dim result(parentOf.Length - 1) As Pose
            For Each index In visitOrder
                If parentOf(index) < 0 Then
                    result(index) = Pose.Identity()
                ElseIf linkOf(index) < 0 Then
                    result(index) = result(parentOf(index))
                Else
                    result(index) = result(parentOf(index)).After(FarPose(links(linkOf(index)), thetas(linkOf(index))))
                End If
            Next
            Return result
        End Function

        ' Tipu koht ja normaal antud olekus (mudeli teljestikus).
        Private Sub Place(item As Corner, thetas As Double(), poses As Pose(), ByRef point As V3, ByRef normal As V3)
            Dim p = item.P, n = item.N
            If item.Bend >= 0 Then
                Dim link = links(item.Bend)
                Dim theta = thetas(item.Bend)
                If item.Alpha > theta + 0.000000001 Then
                    Dim axis = link.Bend.AxisDirection
                    Dim radial = link.NearRadial.Rotate(axis, link.TurnSign * theta)
                    Dim tangent = axis.Cross(radial) * link.TurnSign
                    p = link.Bend.AxisPoint + axis * item.Axial + radial * item.Radius + tangent * ((item.Alpha - theta) * link.NeutralRadius)
                    n = n.Rotate(axis, -link.TurnSign * (item.Alpha - theta))
                End If
            End If
            Dim placed = poses(item.Body)
            point = placed.Map(p)
            normal = placed.Turn(n)
        End Sub

        Private Function Flatness(fractions As IList(Of Double)) As Double
            Dim thetas = Me.Thetas(fractions)
            Dim poses = Me.Poses(thetas)
            Dim worst = 0.0
            For Each patch In patches
                For Each item In patch.Corners
                    Dim p As V3, n As V3
                    Place(item, thetas, poses, p, n)
                    Dim depth = (p - rootOrigin).Dot(rootNormal)
                    worst = Math.Max(worst, Math.Max(depth, -thickness - depth))
                Next
            Next
            Return worst
        End Function

        ''' <summary>Osad järjekorra sammu jaoks: order = mudeli painete numbrid (SheetBend.Index) painutamise järjekorras;
        ''' position = käsil olev samm (−1 = kõik tehtud), fraction = selle painde osa lõppnurgast. Järjekorras puuduvad painded
        ''' on valmis (osa 1).</summary>
        Public Function StageFractions(order As IList(Of Integer), position As Integer, fraction As Double) As Double()
            Dim result(Math.Max(BendCount - 1, 0)) As Double
            For i = 0 To result.Length - 1
                result(i) = 1
            Next
            If order Is Nothing OrElse position < 0 Then Return result
            For stepIndex = 0 To order.Count - 1
                Dim bendIndex = order(stepIndex)
                If bendIndex < 0 OrElse bendIndex >= result.Length Then Continue For
                result(bendIndex) = If(stepIndex < position, 1.0, If(stepIndex = position, Math.Min(Math.Max(fraction, 0), 1), 0.0))
            Next
            Return result
        End Function

        ''' <summary>Detail antud olekus 3D-vaate teljestikus (x, z, −y nagu <see cref="StepSolidView.ViewQuads"/>).
        ''' fractions: iga mudeli painde osa lõppnurgast (0 = sirge, 1 = valmis). tagOf: painde number → MeshQuad.BendIndex
        ''' (nt rea number, et vaade saaks painde esile tõsta); Nothing = märgistust ei ole.</summary>
        Public Function Frame(fractions As IList(Of Double), Optional tagOf As Func(Of Integer, Integer) = Nothing) As List(Of MeshQuad)
            Dim thetas = Me.Thetas(fractions)
            Dim poses = Me.Poses(thetas)
            Dim result As New List(Of MeshQuad)(patches.Count)
            For Each patch In patches
                Dim count = patch.Corners.Length
                Dim points(count - 1) As Vec3
                Dim normals(count - 1) As Vec3
                For c = 0 To count - 1
                    Dim p As V3, n As V3
                    Place(patch.Corners(c), thetas, poses, p, n)
                    points(c) = New Vec3(p.X, p.Z, -p.Y)
                    normals(c) = New Vec3(n.X, n.Z, -n.Y)
                Next
                ' Tahu normaal Newelli järgi (nurkade ringkäik jääb teisendustes samaks); kokku langenud nelinurgal esimese nurga normaal.
                Dim nx = 0.0, ny = 0.0, nz = 0.0
                For c = 0 To count - 1
                    Dim a = points(c), b = points((c + 1) Mod count)
                    nx += (a.Y - b.Y) * (a.Z + b.Z) : ny += (a.Z - b.Z) * (a.X + b.X) : nz += (a.X - b.X) * (a.Y + b.Y)
                Next
                Dim length = Math.Sqrt(nx * nx + ny * ny + nz * nz)
                Dim faceNormal = If(length < 0.000000000001, normals(0), New Vec3(nx / length, ny / length, nz / length))
                result.Add(New MeshQuad With {.Corners = points, .Normal = faceNormal, .EdgeMask = patch.EdgeMask, .Side = patch.Side,
                                              .CornerNormals = If(patch.HasCornerNormals, normals, Nothing),
                                              .BendIndex = If(tagOf Is Nothing OrElse patch.BendTag < 0, -1, tagOf(patch.BendTag))})
            Next
            Return result
        End Function

        ''' <summary>Kogu liikumise ümbris vaate teljestikus antud järjekorra jaoks (iga samm alguses, keskel ja lõpus), et vaade
        ''' animatsiooni ajal ei hüppaks.</summary>
        Public Function Envelope(order As IList(Of Integer)) As (Low As Vec3, High As Vec3)
            Dim minX = Double.MaxValue, minY = Double.MaxValue, minZ = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue, maxZ = Double.MinValue
            Dim states As New List(Of Double()) From {StageFractions(order, -1, 1)}
            If order IsNot Nothing Then
                For stepIndex = 0 To order.Count - 1
                    states.Add(StageFractions(order, stepIndex, 0))
                    states.Add(StageFractions(order, stepIndex, 0.5))
                Next
            End If
            For Each state In states
                Dim thetas = Me.Thetas(state)
                Dim poses = Me.Poses(thetas)
                For Each patch In patches
                    For Each item In patch.Corners
                        Dim p As V3, n As V3
                        Place(item, thetas, poses, p, n)
                        minX = Math.Min(minX, p.X) : maxX = Math.Max(maxX, p.X)
                        minY = Math.Min(minY, p.Z) : maxY = Math.Max(maxY, p.Z)
                        minZ = Math.Min(minZ, -p.Y) : maxZ = Math.Max(maxZ, -p.Y)
                    Next
                Next
            Next
            Return (New Vec3(minX, minY, minZ), New Vec3(maxX, maxY, maxZ))
        End Function
    End Class
End Namespace
