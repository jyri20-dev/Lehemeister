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
                        Dim check = CheckStepMask(sections(axis), tools, (done >> (axis * 2)) And 3, local, turned)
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
                        remaining.Add(New SimFailure With {.Assumed = assumed, .BendIndex = bend, .Turned = turned,
                            .Angle = check.Angle, .Kind = check.Kind, .Element = check.Element, .CrossWall = check.CrossWall,
                            .Text = TrayBendName(bend) & " · " & check.Text})
                    Next
                Next
                failures(done) = remaining
            Next
            Dim candidates = If(possible(goal) Is Nothing, possible, strict)
            Dim best = If(strict(goal) IsNot Nothing, goal,
                Enumerable.Range(0, goal + 1).Where(Function(mask) candidates(mask) IsNot Nothing).
                    OrderByDescending(Function(mask) candidates(mask).Count).ThenByDescending(Function(mask) failures(mask).Any(Function(f) f.CrossWall >= 0)).First())
            Dim steps = candidates(best)
            Dim plan As New SimulationResult With {.Feasible = best = goal, .Steps = steps, .PossibleWithAssumptions = possible(goal) IsNot Nothing,
                .Order = steps.Select(Function(stepInfo) stepInfo.BendIndex).ToArray()}
            If plan.Feasible Then Return plan
            Dim options = failures(best).OrderBy(Function(f) f.Assumed).ThenByDescending(Function(f) f.CrossWall >= 0).ToList()
            plan.Failures = options
            plan.Message = If(options.Count = 0, "Karbi painutusjärjekorda ei leitud.", options(0).Text)
            If possible(goal) IsNot Nothing Then
                For Each failure In plan.Failures
                    failure.Assumed = True
                Next
            End If
            Return plan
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
            Dim toolHeight = Math.Max(tools.Punch.MaxY, If(Double.IsFinite(tools.Punch.Height), tools.Punch.Height, 0))
            Dim ramY = AxisCrossings(tools.Ram).OrderBy(Function(y) y).ToArray()
            For i = 0 To steps
                Dim angle = target * i / steps
                Dim pose = Place(section, tools, localMask, local, angle, turned)
                For Each wall In otherBends
                    Dim shape = ProjectTrayWall(pose, section.Thickness, heights(wall Mod 2))
                    If Not WallCrossesRamAxis(shape, ramY, pose.TipY, toolHeight) Then Continue For
                    Return New SimStepCheck With {.Kind = SimFailureKind.Collision, .Element = SimElement.Ram, .Angle = angle, .CrossWall = wall,
                        .Text = TrayBendName(wall) & " juba painutatud külg ulatub ülemise tala teljele " & Fmt(angle) & "° juures."}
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
            If failure IsNot Nothing Then
                view.CollisionText = failure.Text
                view.FailureKind = failure.Kind
            End If
            Dim wall = If(failure Is Nothing, Nothing, CType(failure.CrossWall, Integer?))
            If wall.GetValueOrDefault(-1) < 0 Then wall = done.Where(Function(b) b \ 2 <> axis).Select(Function(b) CType(b, Integer?)).FirstOrDefault()
            If wall.GetValueOrDefault(-1) >= 0 Then
                view.CrossWall = ProjectTrayWall(placed, sections(axis).Thickness, TrayWallHeights(sections(1 - axis))(wall.Value Mod 2))
            End If
            If failure IsNot Nothing AndAlso failure.Kind = SimFailureKind.Collision Then
                view.Collision = True
                view.CollisionElement = failure.Element
            End If
            Return view
        End Function

    End Module
End Namespace
