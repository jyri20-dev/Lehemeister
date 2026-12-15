Imports System.Globalization

Namespace Bending
    Partial Public Module BendSimulation
        ' Karbi neli painet on kahel teljel. Läbitakse kõik tehtud painete hulgad (kuni 16), kummagi otsaga.
        ' Ristuva seina puhul saab kindlalt hinnata, kas see ulatub templi kogu kõrgusest üle tala teljele.
        ' Templi segmentide paigutus ja DXF-i nurgavabastuse ruumiline kuju jäävad eraldi kontrollida.
        Public Function FindTrayOrder(sections As FlatResult(), tools As BendToolSet, nominalWalls As Boolean) As SimulationResult
            Dim bends = Enumerable.Range(0, 4).Where(Function(b) sections(b \ 2).Angles(b Mod 2) > 0).ToArray()
            Dim goal = bends.Sum(Function(b) 1 << b)
            Dim wallHeights = sections.Select(AddressOf TrayWallHeights).ToArray()
            Dim strict(15) As List(Of SimStep), possible(15) As List(Of SimStep)
            Dim failures(15) As List(Of SimFailure)
            strict(0) = New List(Of SimStep)
            possible(0) = strict(0)
            For done = 0 To goal - 1
                If possible(done) Is Nothing Then Continue For
                Dim remaining As New List(Of SimFailure)
                For Each bend In bends
                    If IsDone(done, bend) Then Continue For
                    Dim nextMask = done Or (1 << bend)
                    Dim axis = bend \ 2, local = bend Mod 2
                    For Each turned In {False, True}
                        Dim check = CheckStepMask(sections(axis), tools, (done >> (axis * 2)) And 3, local, turned,
                            TrayFlangeNames(axis), Function(b) TrayBendName(axis * 2 + b))
                        Dim assumed = OnlyAssumed(check, tools)
                        If check.Ok OrElse assumed Then
                            Dim wall = CheckTrayWall(sections(axis), tools, wallHeights(1 - axis), done, bend, turned)
                            If wall IsNot Nothing Then
                                check = wall
                                assumed = Not nominalWalls
                            End If
                        End If
                        If check.Ok OrElse assumed Then
                            Dim nextStep As New SimStep With {.BendIndex = bend, .Turned = turned, .Angle = sections(axis).Angles(local),
                                .SweepAngle = check.SweepAngle, .UsesTableSpringBack = check.UsesTableSpringBack, .GaugeDistance = check.GaugeDistance}
                            If possible(nextMask) Is Nothing Then possible(nextMask) = New List(Of SimStep)(possible(done)) From {nextStep}
                            If check.Ok Then
                                If strict(done) IsNot Nothing AndAlso strict(nextMask) Is Nothing Then
                                    strict(nextMask) = New List(Of SimStep)(strict(done)) From {nextStep}
                                End If
                                Exit For
                            End If
                        End If
                        Dim failure As New SimFailure With {.Assumed = assumed, .BendIndex = bend, .Turned = turned,
                            .Angle = check.Angle, .Kind = check.Kind, .Element = check.Element, .CrossWall = check.CrossWall,
                            .Flipped = Not sections(axis).Ups(local), .GaugeDistance = check.GaugeDistance,
                            .ContactX = check.ContactX, .ContactY = check.ContactY,
                            .Text = TrayBendName(bend) & " · " & check.Text}
                        failure.Details.AddRange(check.Details.Where(Function(line) Not line.StartsWith("Enne tehtud:", StringComparison.Ordinal)))
                        Dim doneMask = done
                        Dim before = Enumerable.Range(0, 4).Where(Function(b) IsDone(doneMask, b)).Select(AddressOf TrayBendName).ToList()
                        Dim solution = failure.Details.FindIndex(Function(line) line.StartsWith("Lahendus:", StringComparison.Ordinal))
                        failure.Details.Insert(If(solution < 0, failure.Details.Count, solution),
                            "Enne tehtud: " & If(before.Count = 0, "mitte midagi (esimene paine)", String.Join(", ", before)) & ".")
                        remaining.Add(failure)
                    Next
                Next
                failures(done) = remaining
            Next
            Dim candidates = If(possible(goal) Is Nothing, possible, strict)
            Dim best = If(strict(goal) IsNot Nothing, goal,
                Enumerable.Range(0, goal + 1).Where(Function(mask) candidates(mask) IsNot Nothing).
                    OrderByDescending(Function(mask) candidates(mask).Count).ThenByDescending(Function(mask) failures(mask).Any(Function(f) f.CrossWall >= 0)).First())
            Dim steps = candidates(best)
            For i = 0 To steps.Count - 1
                Dim axisOf = steps(i).BendIndex \ 2
                steps(i).Flipped = Not sections(axisOf).Ups(steps(i).BendIndex Mod 2)
                steps(i).TurnNeeded = i > 0 AndAlso steps(i).Turned <> steps(i - 1).Turned
                steps(i).FlipNeeded = i > 0 AndAlso steps(i).Flipped <> steps(i - 1).Flipped
            Next
            Dim plan As New SimulationResult With {.Feasible = best = goal, .Steps = steps, .PossibleWithAssumptions = possible(goal) IsNot Nothing,
                .Order = steps.Select(Function(stepInfo) stepInfo.BendIndex).ToArray()}
            If plan.Feasible Then Return plan
            Dim options = failures(best).OrderBy(Function(f) f.Assumed).ThenByDescending(Function(f) f.CrossWall >= 0).ToList()
            plan.Failures = options
            plan.Message = If(options.Count = 0, "Karbi painutusjärjekorda ei leitud.", options(0).Text)
            If options.Count > 1 Then
                Dim tried = options.Skip(1).Select(Function(f) TrayBendName(f.BendIndex) & If(f.Turned, " (pööratult)", "") & ": " &
                    If(f.Text = options(0).Text OrElse f.Text.Substring(f.Text.IndexOf("·"c) + 1) = options(0).Text.Substring(options(0).Text.IndexOf("·"c) + 1),
                        "sama takistus", f.Text.Substring(f.Text.IndexOf("·"c) + 2))).Distinct().ToList()
                options(0).Details.Add("Proovitud ka: " & String.Join("; ", tried) & ".")
            End If
            If possible(goal) IsNot Nothing Then
                For Each failure In plan.Failures
                    failure.Assumed = True
                Next
            End If
            Return plan
        End Function

        ' Karbi ristlõike ääred: 0 = A sein, 1 = põhi, 2 = B sein.
        Private Function TrayFlangeNames(axis As Integer) As Func(Of Integer, String)
            Return Function(k) If(k = 1, "PL" & (axis + 1).ToString(CultureInfo.InvariantCulture) & " põhi", TrayWallName(axis * 2 + If(k = 0, 0, 1)))
        End Function

        Public Function TrayWallName(bend As Integer) As String
            Return "PL" & (1 + bend \ 2).ToString(CultureInfo.InvariantCulture) & " " & If(bend Mod 2 = 0, "A", "B") & " sein"
        End Function

        ' Plaani sammu kirjeldus operaatorile: kuidas karp on pingis (sisestus, asend, tagapiire).
        Public Function TrayStepLines(sections As FlatResult(), stepInfo As SimStep) As List(Of String)
            Dim axis = stepInfo.BendIndex \ 2, local = stepInfo.BendIndex Mod 2
            Dim lines = InsertionLines(sections(axis).BendCount, local, stepInfo.Turned, Not sections(axis).Ups(local), stepInfo.GaugeDistance, TrayFlangeNames(axis))
            If stepInfo.TurnNeeded Then lines.Add("Enne seda sammu: vaheta karbi otsad.")
            Return lines
        End Function

        Public Function TrayBendName(bend As Integer) As String
            Return "PL" & (1 + bend \ 2).ToString(CultureInfo.InvariantCulture) & " paine " &
                   If(bend Mod 2 = 0, "A", "B")
        End Function

        Private Function TrayWallHeights(section As FlatResult) As Double()
            Dim profile = BendGeometry.BuildProfile(section)
            Dim floor = profile.SegmentFlange.IndexOf(1)
            Dim a = profile.FaceA(floor), b = profile.FaceB(floor)
            Dim normalX = (b.X - a.X) / section.Thickness, normalY = (b.Y - a.Y) / section.Thickness
            Dim last = profile.FaceA.Count - 1
            Return {ProjHeight(profile, 0, normalX, normalY, (a.X + b.X) / 2, (a.Y + b.Y) / 2),
                    ProjHeight(profile, last, normalX, normalY, (a.X + b.X) / 2, (a.Y + b.Y) / 2)}
        End Function

        Private Function ProjHeight(profile As BendProfile, index As Integer, nx As Double, ny As Double, ox As Double, oy As Double) As Double
            Dim a = profile.FaceA(index), b = profile.FaceB(index)
            Dim ha = (a.X - ox) * nx + (a.Y - oy) * ny, hb = (b.X - ox) * nx + (b.Y - oy) * ny
            Return If(Math.Abs(ha) > Math.Abs(hb), ha, hb)
        End Function

        Private Function ProjectTrayWall(pose As Pose, thickness As Double, height As Double) As SimPoint()
            Dim floor = pose.SegmentFlange.IndexOf(1)
            Dim a As New SimPoint((pose.AX(floor) + pose.BX(floor)) / 2, (pose.AY(floor) + pose.BY(floor)) / 2)
            Dim b As New SimPoint((pose.AX(floor + 1) + pose.BX(floor + 1)) / 2, (pose.AY(floor + 1) + pose.BY(floor + 1)) / 2)
            Dim x = (pose.BX(floor) - pose.AX(floor)) * height / thickness
            Dim y = (pose.BY(floor) - pose.AY(floor)) * height / thickness
            Return {a, b, New SimPoint(b.X + x, b.Y + y), New SimPoint(a.X + x, a.Y + y), a}
        End Function

        Private Function CheckTrayWall(section As FlatResult, tools As BendToolSet, heights As Double(), done As Integer, bend As Integer, turned As Boolean) As SimStepCheck
            Dim axis = bend \ 2, local = bend Mod 2
            Dim otherBends = Enumerable.Range((1 - axis) * 2, 2).Where(Function(wall) IsDone(done, wall)).ToArray()
            If otherBends.Length = 0 Then Return Nothing
            Dim localMask = (done >> (axis * 2)) And 3
            Dim target = SweepTarget(section, local, tools)
            Dim steps = Math.Max(1, CInt(Math.Ceiling(target / MaxStepDegrees)))
            Dim toolHeight = PunchHeight(tools)
            Dim ramY = AxisCrossings(tools.Ram).OrderBy(Function(y) y).ToArray()
            Dim poses = Enumerable.Range(0, steps + 1).Select(Function(i) Place(section, tools, localMask, local, target * i / steps, turned)).ToArray()
            For i = 0 To steps
                Dim angle = target * i / steps
                Dim pose = poses(i)
                For Each wall In otherBends
                    Dim height = heights(wall Mod 2)
                    Dim shape = ProjectTrayWall(pose, section.Thickness, height)
                    If Not WallCrossesRamAxis(shape, ramY, pose.TipY, toolHeight) Then Continue For
                    Dim wallY = AxisCrossings(shape).OrderBy(Function(y) y).ToArray()
                    Dim check As New SimStepCheck With {.Kind = SimFailureKind.Collision, .Element = SimElement.Ram, .Angle = angle, .CrossWall = wall,
                        .BendIndex = local, .Turned = turned, .Flipped = Not section.Ups(local),
                        .ContactX = 0, .ContactY = Math.Max(wallY(0), pose.TipY + toolHeight),
                        .GaugeDistance = Math.Max(poses(0).AX.Max(), poses(0).BX.Max())}
                    ' Kui kõrge peaks tempel olema, et sein mahuks kogu käigu jooksul templi kõrguse sisse (1 mm puutevaru).
                    Dim needed = 0.0
                    For Each other In poses
                        Dim crossing = AxisCrossings(ProjectTrayWall(other, section.Thickness, height)).OrderBy(Function(y) y).ToArray()
                        If crossing.Length = 2 Then needed = Math.Max(needed, crossing(1) - other.TipY + 1)
                    Next
                    ' Suurim seina kõrgus, mis selle templiga mahub (poolitus 0,5 mm täpsusega).
                    Dim low = 0.0, high = height
                    While high - low > 0.5
                        Dim middle = (low + high) / 2
                        Dim fits = poses.All(Function(other) Not WallCrossesRamAxis(ProjectTrayWall(other, section.Thickness, middle), ramY, other.TipY, toolHeight))
                        If fits Then low = middle Else high = middle
                    End While
                    check.Text = TrayWallName(wall) & " (" & Fmt(height) & " mm) põrkab " & Fmt(angle) & "° juures templi kinnitusega: tempel " &
                        tools.Punch.Name.Trim() & " ulatub tipust " & Fmt(toolHeight) & " mm, selle karbi jaoks on vaja üle " & Fmt(Math.Ceiling(needed)) & " mm."
                    check.Details.Add("Mis põrkab: juba painutatud " & TrayWallName(wall) & ", kõrgus " & Fmt(height) & " mm. See seisab painutatava painde otsas ja tõuseb painde ajal koos põhjaga.")
                    check.Details.Add("Millega: " & ElementLongName(SimElement.Ram, tools) & ". Templi segmendid mahuvad seinte vahele, aga tala ja kinnitus on kogu pingi pikkuses.")
                    check.Details.Add("Millal: " & Fmt(angle) & "° juures, sihtnurk " & Fmt(section.Angles(local)) & "°. Sein läbib templi telje " &
                        Fmt(wallY(0) - pose.TipY) & "…" & Fmt(wallY(1) - pose.TipY) & " mm kõrgusel templi tipust.")
                    check.Details.Add("Mõõdud: templi kõrgus tipust " & Fmt(toolHeight) & " mm; vaja üle " & Fmt(Math.Ceiling(needed)) & " mm; selle templiga mahub sein kuni ~" & Fmt(Math.Floor(low)) & " mm.")
                    check.Details.AddRange(InsertionLines(section.BendCount, local, turned, check.Flipped, check.GaugeDistance, TrayFlangeNames(axis)))
                    check.Details.Add("Lahendus: tempel kõrgusega üle " & Fmt(Math.Ceiling(needed)) & " mm, madalam sein (≤ " & Fmt(Math.Floor(low)) &
                        " mm), teine painutusjärjekord või karp osadest (nt nurgad keevitada).")
                    Return check
                Next
            Next
            Return Nothing
        End Function

        Private Function WallCrossesRamAxis(shape As SimPoint(), ramY As Double(), tipY As Double, toolHeight As Double) As Boolean
            ' Ristuva seina projektsioon peab läbima tala kesktelge üle kogu templi kõrguse. Jäta 1 mm puutevaru.
            Dim wallY = AxisCrossings(shape).OrderBy(Function(y) y).ToArray()
            If wallY.Length <> 2 Then Return False
            For i = 0 To ramY.Length - 2 Step 2
                Dim bottom = tipY + Math.Max(toolHeight, ramY(i))
                Dim top = tipY + ramY(i + 1)
                If Math.Min(wallY(1), top) - Math.Max(wallY(0), bottom) > 1 Then Return True
            Next
            Return False
        End Function

        Private Iterator Function AxisCrossings(shape As SimPoint()) As IEnumerable(Of Double)
            For i = 0 To shape.Length - 2
                Dim a = shape(i), b = shape(i + 1)
                If (a.X > 0) <> (b.X > 0) Then Yield a.Y + (b.Y - a.Y) * (-a.X) / (b.X - a.X)
            Next
        End Function

        Public Function TrayFrame(sections As FlatResult(), tools As BendToolSet, done As IEnumerable(Of Integer), bend As Integer,
                                  angle As Double, turned As Boolean, Optional failure As SimFailure = Nothing) As SimulationFrame
            Dim axis = bend \ 2, local = bend Mod 2
            Dim mask = DoneMask(sections(axis), done.Where(Function(b) b \ 2 = axis).Select(Function(b) b Mod 2))
            Dim placed = Place(sections(axis), tools, mask, local, angle, turned)
            Dim view = MakeFrame(sections(axis), tools, mask, local, angle, turned)
            Dim reached = failure IsNot Nothing AndAlso failure.Kind = SimFailureKind.Collision AndAlso angle >= failure.Angle - 0.01
            If failure IsNot Nothing Then
                view.CollisionText = failure.Text
                view.FailureKind = failure.Kind
                view.Details.AddRange(failure.Details)
            End If
            Dim heights = TrayWallHeights(sections(1 - axis))
            For Each wall In done.Where(Function(b) b \ 2 <> axis).Distinct()
                Dim colliding = reached AndAlso failure.CrossWall = wall
                view.CrossWalls.Add(New SimCrossWall With {
                    .Shape = ProjectTrayWall(placed, sections(axis).Thickness, heights(wall Mod 2)), .Height = heights(wall Mod 2),
                    .Thickness = sections(1 - axis).Thickness, .Name = TrayWallName(wall), .Colliding = colliding,
                    .Side = If(wall Mod 2 = 0, -1, 1) * If(turned, -1, 1)})
            Next
            Dim shown = view.CrossWalls.FirstOrDefault(Function(w) w.Colliding)
            If shown Is Nothing Then shown = view.CrossWalls.FirstOrDefault()
            If shown IsNot Nothing Then view.CrossWall = shown.Shape
            If reached Then
                view.Collision = True
                view.CollisionElement = failure.Element
                If Double.IsFinite(failure.ContactX) Then view.ContactPoint = New SimPoint(failure.ContactX, failure.ContactY)
            ElseIf failure IsNot Nothing AndAlso view.Collision AndAlso failure.CrossWall >= 0 Then
                ' Seinaga takistuseni ei ole veel jõutud; ristlõige ise on vaba.
                view.Collision = False
            End If
            Return view
        End Function

    End Module
End Namespace
