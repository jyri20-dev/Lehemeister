Imports System.Collections.Generic
Imports System.Linq
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Drafting

' 1.37.0: joonistuskäsud. Küsimuste järjekord ja see, mida arv käsureal tähendab, on samad mis tema 2D CAD-is:
'   joon            esimene punkt, teine punkt; järgmine joon algab uuest kohast (soovi korral valik "Jätka")
'   horisontaal     punkt, siis teine punkt või pikkus
'   nurga all       punkt, nurk X-telje suhtes, pikkus
'   hulknurk        punkt, siis iga lõigu punkt või nurk ja pikkus
'   ring            keskpunkt, läbimõõt (või raadius); järgmised klõpsud panevad sama suuri ringe
'   kaar            alati vastupäeva
' Iga käsk on olemas ka abijoonena (aux), kui sellel on mõtet.
Partial Friend NotInheritable Class CadWorkspace

    ' ---------- jooned ----------

    Private Iterator Function StepsLine(aux As Boolean) As IEnumerable(Of CadStep)
        Dim start As DPoint? = Nothing
        Do
            If Not start.HasValue Then
                Dim first = AskSpot("Sisesta esimene punkt.")
                Yield first
                start = first.Spot
            End If
            Dim a = start.Value
            Dim second = AskSpot("Sisesta teine punkt (arv = pikkus hiire suunas).", a, Function(p) Ghosts(DraftCurve.Line(a, p)))
            Yield second
            start = Nothing
            If a.DistanceTo(second.Spot) < 0.0000001 Then
                Say("Punktid on samas kohas.")
                Continue Do
            End If
            Draw(DraftCurve.Line(a, second.Spot), aux)
            If continueLines AndAlso Not aux Then start = second.Spot
        Loop
    End Function

    Private Iterator Function StepsAxisLine(horizontal As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Sisesta esimene punkt.")
            Yield first
            Dim a = first.Spot
            Dim ending = Function(p As DPoint) If(horizontal, New DPoint(p.X, a.Y), New DPoint(a.X, p.Y))
            Dim second = AskSpotOrValue("Sisesta teine punkt või pikkus.", a, Function(p) Ghosts(DraftCurve.Line(a, ending(p))),
                                        Function(value, mouse) If(horizontal, New DPoint(a.X + If(mouse.X < a.X, -value, value), a.Y), New DPoint(a.X, a.Y + If(mouse.Y < a.Y, -value, value))))
            Yield second
            Dim b As DPoint
            If second.Gave = StepAnswer.Value Then
                Dim pointer = If(RunningSteps() IsNot Nothing AndAlso RunningSteps().MouseKnown, RunningSteps().MousePointer, a)
                Dim side = If(If(horizontal, pointer.X - a.X, pointer.Y - a.Y) < 0, -1.0, 1.0)
                b = If(horizontal, New DPoint(a.X + side * second.Number, a.Y), New DPoint(a.X, a.Y + side * second.Number))
            Else
                b = ending(second.Spot)
            End If
            If a.DistanceTo(b) < 0.0000001 Then Say("Pikkus peab olema nullist erinev.") Else Draw(DraftCurve.Line(a, b), False)
        Loop
    End Function

    ''' <summary>Joon nurga all: punkt, nurk X-telje suhtes (või teine punkt), pikkus. Abijoonel pikkust ei küsita.</summary>
    Private Iterator Function StepsAngleLine(aux As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot(If(aux, "Klõpsa punkti, mida abijoon läbib.", "Sisesta alguspunkt."))
            Yield first
            Dim a = first.Spot
            Dim turn = AskSpotOrValue("Sisesta nurk X-telje suhtes või klõpsa punkti.", a, Function(p) Ghosts(DraftCurve.Line(a, p)), AtAngle(a))
            Yield turn
            Dim u = If(turn.Gave = StepAnswer.Value, DPoint.Polar(turn.Number * Math.PI / 180), (turn.Spot - a).Unit())
            If aux Then
                Draw(DraftCurve.Line(a, a + u), True)
                Continue Do
            End If
            Dim far = AskSpotOrValue("Sisesta joone pikkus või klõpsa punkti.", a, Function(p) Ghosts(DraftCurve.Line(a, a + (p - a).Dot(u) * u)), AtLength(a, u))
            Yield far
            Dim length = If(far.Gave = StepAnswer.Value, far.Number, (far.Spot - a).Dot(u))
            If Math.Abs(length) < 0.0000001 Then Say("Pikkus peab olema nullist erinev.") Else Draw(DraftCurve.Line(a, a + length * u), False)
        Loop
    End Function

    ''' <summary>Ristjoon: element ja punkt, mida joon läbib.</summary>
    Private Iterator Function StepsPerpendicular(aux As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Vali element, millega joon on risti.", AddressOf IsCurve)
            Yield pick
            Dim base = pick.Hit.Curve
            Dim made = Function(p As DPoint)
                           If base.IsArc Then
                               ' Ringiga risti: läbi keskpunkti, joon algab ringilt.
                               Dim edge = base.Center + base.Radius * (p - base.Center).Unit()
                               Return DraftCurve.Line(edge, p)
                           End If
                           Dim foot = base.At(base.Locate(p))
                           If foot.DistanceTo(p) > 0.000001 Then Return DraftCurve.Line(foot, p)
                           Return If(aux, DraftCurve.Line(foot, foot + base.Heading(0).Left()), Nothing)
                       End Function
            Dim through = AskSpot("Klõpsa punkti ristjoonel.", Nothing, Function(p) Ghosts(made(p)))
            through.Chosen = New List(Of DraftCurve) From {base}
            Yield through
            Dim result = made(through.Spot)
            If result Is Nothing OrElse result.Length < 0.0000001 Then Say("Punkt on elemendil: joonel ei ole pikkust.") Else Draw(result, aux)
        Loop
    End Function

    Private Iterator Function StepsTangent(aux As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Klõpsa kaarel või ringil ligikaudset puutepunkti.", AddressOf IsRound, "Siin ei ole kaart ega ringi.")
            Yield pick
            Dim round = pick.Hit.Curve, near = pick.Spot
            Dim made = Function(p As DPoint) As DraftCurve
                           Dim touch = DraftGeometry.TangentPoint(round, near, p)
                           If Not touch.HasValue Then Return Nothing
                           If touch.Value.DistanceTo(p) < 0.000001 Then Return If(aux, DraftCurve.Line(p, p + (p - round.Center).Left()), Nothing)
                           Return DraftCurve.Line(touch.Value, p)
                       End Function
            Dim through = AskSpot("Sisesta puutuja lõpp-punkt.", Nothing, Function(p) Ghosts(made(p)))
            through.Chosen = New List(Of DraftCurve) From {round}
            Yield through
            Dim result = made(through.Spot)
            If result Is Nothing Then Say("Sellest punktist puutujat ei ole (punkt on ringi sees).") Else Draw(result, aux)
        Loop
    End Function

    Private Iterator Function StepsTangentTwo(aux As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim first = AskItem("Klõpsa esimesel kaarel ligikaudset puutepunkti.", AddressOf IsRound, "Siin ei ole kaart ega ringi.")
            Yield first
            Dim second = AskItem("Klõpsa teisel kaarel ligikaudset puutepunkti.", Function(found) IsRound(found) AndAlso Not found.Same(first.Hit), "Siin ei ole teist kaart ega ringi.")
            second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
            second.Preview = Function(p)
                                 Dim other = PieceNear(p, PixelsToMm(10), second.Accept)
                                 Return Ghosts(If(other.Found, DraftGeometry.CommonTangent(first.Hit.Curve, first.Spot, other.Curve, p), Nothing))
                             End Function
            Yield second
            Dim result = DraftGeometry.CommonTangent(first.Hit.Curve, first.Spot, second.Hit.Curve, second.Spot)
            If result Is Nothing Then Say("Nendel ringidel ei ole sellist ühist puutujat.") Else Draw(result, aux)
        Loop
    End Function

    ''' <summary>Hulknurk (kontuur lõikude kaupa): iga järgmine punkt klõpsuga, X,Y või nurga ja pikkusega.</summary>
    Private Iterator Function StepsPolygon() As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Sisesta hulknurga esimene punkt.")
            Yield first
            Dim start = first.Spot, a = first.Spot
            Dim count = 0
            Do
                Dim from = a
                Dim following = AskSpotOrValue(If(count >= 2, "Sisesta järgmine punkt või nurk (Enter sulgeb kontuuri).", "Sisesta järgmine punkt või nurk."), from, Function(p) Ghosts(DraftCurve.Line(from, p)), AtAngle(from))
                following.WantsBlank = count >= 2
                following.NumberFirst = False
                Yield following
                Dim b As DPoint
                If following.Gave = StepAnswer.Blank Then
                    b = start
                ElseIf following.Gave = StepAnswer.Value Then
                    Dim u = DPoint.Polar(following.Number * Math.PI / 180)
                    Dim far = AskSpotOrValue("Sisesta lõigu pikkus või klõpsa punkti.", from, Function(p) Ghosts(DraftCurve.Line(from, from + (p - from).Dot(u) * u)), AtLength(from, u))
                    Yield far
                    b = from + If(far.Gave = StepAnswer.Value, far.Number, (far.Spot - from).Dot(u)) * u
                Else
                    b = following.Spot
                End If
                If from.DistanceTo(b) < 0.0000001 Then
                    Say("Pikkus peab olema nullist erinev.")
                    Continue Do
                End If
                Draw(DraftCurve.Line(from, b), False)
                a = b
                count += 1
                If b.DistanceTo(start) < 0.000001 Then
                    Report(DxfSorter.UiText.Translate("Kontuur on kinni."))
                    Exit Do
                End If
            Loop
        Loop
    End Function

    Private Shared Function BoxSides(a As DPoint, b As DPoint) As List(Of DraftCurve)
        Dim c = New DPoint(b.X, a.Y), d = New DPoint(a.X, b.Y)
        Return New List(Of DraftCurve) From {DraftCurve.Line(a, c), DraftCurve.Line(c, b), DraftCurve.Line(b, d), DraftCurve.Line(d, a)}
    End Function

    Private Iterator Function StepsRectangle() As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Sisesta esimene punkt.")
            Yield first
            Dim a = first.Spot
            Dim second = AskSpot("Sisesta laius ja kõrgus (300 200 või 300x200) või klõpsa vastasnurka.", a, Function(p) BoxSides(a, p))
            second.WantsSize = True
            second.IgnoresOrtho = True
            Yield second
            Dim far = second.Spot
            If second.Gave = StepAnswer.Value Then
                Dim wide = second.Number
                Dim tall = AskSpotOrValue("Sisesta kõrgus või klõpsa vastasnurka (Enter = ruut).", a, Function(p) BoxSides(a, New DPoint(a.X + wide, p.Y)), Function(value, mouse) New DPoint(a.X + wide, a.Y + value))
                tall.Lead = DxfSorter.UiText.Translate("Laius") & " " & Mm(wide)
                tall.WantsBlank = True
                tall.IgnoresOrtho = True
                Yield tall
                far = New DPoint(a.X + wide, If(tall.Gave = StepAnswer.Spot, tall.Spot.Y, a.Y + If(tall.Gave = StepAnswer.Value, tall.Number, Math.Abs(wide))))
            End If
            If Math.Abs(far.X - a.X) < 0.0000001 OrElse Math.Abs(far.Y - a.Y) < 0.0000001 Then
                Say("Ristkülikul peab olema laius ja kõrgus.")
            Else
                Draw(BoxSides(a, far), False)
            End If
        Loop
    End Function

    ''' <summary>Korrapärane hulknurk: keskpunkt, külgede arv, nurga koht või raadius.</summary>
    Private Iterator Function StepsRegular() As IEnumerable(Of CadStep)
        Dim count = AskValue("Sisesta külgede arv.")
        Yield count
        While count.Number < 3 OrElse count.Number > 200 OrElse count.Number <> Math.Floor(count.Number)
            Say("Külgede arv on täisarv 3 kuni 200.")
            count = AskValue("Sisesta külgede arv.")
            Yield count
        End While
        Dim sides = CInt(count.Number)
        Do
            Dim middle = AskSpot("Sisesta keskpunkt.")
            Yield middle
            Dim c = middle.Spot
            Dim made = Function(p As DPoint) As List(Of DraftCurve)
                           Dim points = Enumerable.Range(0, sides).Select(Function(index) c + DPoint.Polar((p - c).Angle + index * DraftCurve.TwoPi / sides, (p - c).Size)).ToList()
                           Return points.Select(Function(spot, index) DraftCurve.Line(spot, points((index + 1) Mod sides))).ToList()
                       End Function
            Dim corner = AskSpotOrValue("Klõpsa hulknurga nurka või sisesta ümbermõõduringi läbimõõt.", c, Function(p) made(p), Function(value, mouse) c + New DPoint(0, value / 2))
            Yield corner
            Dim place = If(corner.Gave = StepAnswer.Value, c + New DPoint(0, corner.Number / 2), corner.Spot)
            If c.DistanceTo(place) < 0.0000001 Then Say("Mõõt peab olema suurem kui 0.") Else Draw(made(place), False)
        Loop
    End Function

    ' ---------- ringid ----------

    ''' <summary>Ring keskpunkti ja läbimõõdu (või raadiuse) järgi; samas suuruses ringe saab panna järjest.</summary>
    Private Iterator Function StepsCircle(byDiameter As Boolean, aux As Boolean) As IEnumerable(Of CadStep)
        Dim radius = 0.0
        Dim center As DPoint? = Nothing
        Do
            If radius <= 0 Then
                If Not center.HasValue Then
                    Dim middle = AskSpot("Sisesta keskpunkt.")
                    Yield middle
                    center = middle.Spot
                End If
                Dim c = center.Value
                Dim size = AskSpotOrValue(If(byDiameter, "Sisesta läbimõõt või klõpsa punkti ringjoonel.", "Sisesta raadius või klõpsa punkti ringjoonel."), c, Function(p) Ghosts(DraftCurve.Circle(c, c.DistanceTo(p))), AtDistance(c, If(byDiameter, 0.5, 1.0)))
                Yield size
                Dim wanted = If(size.Gave = StepAnswer.Value, If(byDiameter, size.Number / 2, size.Number), c.DistanceTo(size.Spot))
                If wanted <= 0.0000001 Then
                    Say("Mõõt peab olema suurem kui 0.")
                    Continue Do
                End If
                radius = wanted
                Draw(DraftCurve.Circle(c, radius), aux)
                Continue Do
            End If
            Dim r = radius
            Dim another = AskSpotOrValue(If(byDiameter, "Sisesta järgmine keskpunkt (sama ring) või uus läbimõõt.", "Sisesta järgmine keskpunkt (sama ring) või uus raadius."),
                                         preview:=Function(p)
                                                      Dim fresh = RunningSteps()?.TypedNumbers()
                                                      Return Ghosts(DraftCurve.Circle(p, If(fresh IsNot Nothing AndAlso fresh(0) > 0, If(byDiameter, fresh(0) / 2, fresh(0)), r)))
                                                  End Function, pointFirst:=True)
            Yield another
            If another.Gave = StepAnswer.Value Then
                If another.Number <= 0 Then Say("Mõõt peab olema suurem kui 0.") Else radius = If(byDiameter, another.Number / 2, another.Number)
            Else
                Draw(DraftCurve.Circle(another.Spot, r), aux)
            End If
        Loop
    End Function

    ''' <summary>Ring kahe punkti (läbimõõdu otste) järgi.</summary>
    Private Iterator Function StepsCircleTwoPoints(aux As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Sisesta läbimõõdu alguspunkt.")
            Yield first
            Dim a = first.Spot
            Dim second = AskSpot("Sisesta läbimõõdu lõpp-punkt.", a, Function(p) Ghosts(DraftCurve.Circle(0.5 * (a + p), a.DistanceTo(p) / 2)))
            Yield second
            If a.DistanceTo(second.Spot) < 0.0000001 Then Say("Punktid on samas kohas.") Else Draw(DraftCurve.Circle(0.5 * (a + second.Spot), a.DistanceTo(second.Spot) / 2), aux)
        Loop
    End Function

    ''' <summary>Ring kolme punkti järgi; kolmanda punkti asemel sobib raadius.</summary>
    Private Iterator Function StepsCircleThreePoints(aux As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Sisesta ringi esimene punkt.")
            Yield first
            Dim a = first.Spot
            Dim second = AskSpot("Sisesta ringi teine punkt.", a, Function(p) Ghosts(DraftCurve.Line(a, p)))
            Yield second
            Dim b = second.Spot
            Dim third = AskSpotOrValue("Sisesta ringi kolmas punkt või raadius.", Nothing, Function(p) Ghosts(DraftGeometry.CircleThrough(a, b, p)),
                                       Function(value, mouse)
                                           Dim circle = DraftGeometry.CircleTwoPoints(a, b, value, mouse)
                                           If circle Is Nothing Then Return mouse
                                           ' Ringi punkt, mis ei ole kummagi antud punkti lähedal.
                                           Return Enumerable.Range(0, 8).Select(Function(k) circle.At(k / 8.0)).OrderByDescending(Function(p) Math.Min(p.DistanceTo(a), p.DistanceTo(b))).First()
                                       End Function)
            third.NumberFirst = False
            Yield third
            Dim round = If(third.Gave = StepAnswer.Value, DraftGeometry.CircleTwoPoints(a, b, third.Number, If(RunningSteps()?.RawPointer, a)), DraftGeometry.CircleThrough(a, b, third.Spot))
            If round Is Nothing Then Say("Sellist ringi ei ole (punktid on ühel sirgel või raadius on liiga väike).") Else Draw(round, aux)
        Loop
    End Function

    Private Iterator Function StepsConcentric(aux As Boolean, arcs As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem(If(arcs, "Vali kaar.", "Vali ring või kaar."), Function(found) IsRound(found) AndAlso Not (arcs AndAlso found.Curve.IsCircle), "Siin ei ole kaart ega ringi.")
            Yield pick
            Dim base = pick.Hit.Curve
            Dim made = Function(radius As Double) As DraftCurve
                           If radius <= 0.0000001 Then Return Nothing
                           Return If(arcs, DraftCurve.Arc(base.Center, radius, base.StartAngle, base.Sweep), DraftCurve.Circle(base.Center, radius))
                       End Function
            Dim gap = AskSpotOrValue("Sisesta vahekaugus (pluss väljapoole, miinus sissepoole) või klõpsa punkti ringjoonel.", Nothing, Function(p) Ghosts(made(base.Center.DistanceTo(p))),
                                     Function(value, mouse) AtDistance(base.Center)(Math.Max(0, base.Radius + value), mouse))
            gap.Chosen = New List(Of DraftCurve) From {base}
            Yield gap
            Dim result = made(If(gap.Gave = StepAnswer.Value, base.Radius + gap.Number, base.Center.DistanceTo(gap.Spot)))
            If result Is Nothing Then Say("Raadius jääks alla nulli.") Else Draw(result, aux)
        Loop
    End Function

    ''' <summary>
    ''' Ring puutujate järgi: tangents puutepunkti ja points punkti; byRadius: kaks puutujat (või puutuja ja punkt) ning raadius;
    ''' byCenter: puutuja ja keskpunkt.
    ''' </summary>
    Private Iterator Function StepsCircleTangents(tangents As Integer, points As Integer, byRadius As Boolean, aux As Boolean) As IEnumerable(Of CadStep)
        Dim ordinals = {"esimest", "teist", "kolmandat"}
        Do
            Dim rules As New List(Of DraftGeometry.CircleRule)
            Dim chosen As New List(Of DraftCurve)
            For index = 1 To tangents
                Dim known = chosen.ToList()
                Dim pick = AskItem("Klõpsa " & ordinals(index - 1) & " puutujat ligikaudses puutepunktis.", Function(found) IsCurve(found) AndAlso Not known.Contains(found.Curve), "Siin ei ole elementi, mida ring saaks puudutada.")
                pick.Chosen = known
                If index = tangents AndAlso points = 0 AndAlso Not byRadius Then
                    pick.Preview = Function(p)
                                       Dim last = PieceNear(p, PixelsToMm(10), pick.Accept)
                                       If Not last.Found Then Return Ghosts()
                                       Return Ghosts(DraftGeometry.CircleByRules(rules.Concat({DraftGeometry.CircleRule.Tangent(last.Curve, p)}).ToList()))
                                   End Function
                End If
                Yield pick
                rules.Add(DraftGeometry.CircleRule.Tangent(pick.Hit.Curve, pick.Spot))
                chosen.Add(pick.Hit.Curve)
            Next
            For index = 1 To points
                Dim ask = AskSpot(If(points = 1, "Klõpsa punkti ringjoonel.", If(index = 1, "Klõpsa esimest punkti ringjoonel.", "Klõpsa teist punkti ringjoonel.")))
                ask.Chosen = chosen.ToList()
                If index = points AndAlso Not byRadius Then ask.Preview = Function(p) Ghosts(DraftGeometry.CircleByRules(rules.Concat({DraftGeometry.CircleRule.Pass(p)}).ToList()))
                Yield ask
                rules.Add(DraftGeometry.CircleRule.Pass(ask.Spot))
            Next
            Dim radius = 0.0
            If byRadius Then
                Dim size = AskValue("Sisesta raadius.")
                size.Chosen = chosen.ToList()
                Yield size
                If size.Number <= 0 Then
                    Say("Mõõt peab olema suurem kui 0.")
                    Continue Do
                End If
                radius = size.Number
            End If
            Dim round = DraftGeometry.CircleByRules(rules, radius)
            If round Is Nothing Then Say("Sellist ringi ei leitud.") Else Draw(round, aux)
        Loop
    End Function

    ''' <summary>Abiring: puutuja ja keskpunkt.</summary>
    Private Iterator Function StepsCircleTangentCenter(aux As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Klõpsa elementi, mida ring puudutab.", AddressOf IsCurve)
            Yield pick
            Dim base = pick.Hit.Curve, near = pick.Spot
            Dim made = Function(c As DPoint) As DraftCurve
                           Dim radius As Double
                           If base.IsArc Then
                               Dim outside = Math.Abs(c.DistanceTo(base.Center) - base.Radius), inside = c.DistanceTo(base.Center) + base.Radius
                               ' Kumb puutepunkt on klõpsule lähemal: ringi lähem või kaugem külg.
                               Dim u = (c - base.Center).Unit()
                               radius = If((base.Center + base.Radius * u).DistanceTo(near) <= (base.Center - base.Radius * u).DistanceTo(near), outside, inside)
                           Else
                               radius = base.At(base.Locate(c)).DistanceTo(c)
                           End If
                           Return If(radius < 0.0000001, Nothing, DraftCurve.Circle(c, radius))
                       End Function
            Dim middle = AskSpot("Sisesta keskpunkt.", Nothing, Function(p) Ghosts(made(p)))
            middle.Chosen = New List(Of DraftCurve) From {base}
            Yield middle
            Dim result = made(middle.Spot)
            If result Is Nothing Then Say("Keskpunkt on elemendil.") Else Draw(result, aux)
        Loop
    End Function

    ' ---------- kaared ----------

    Private Iterator Function StepsArcCenter() As IEnumerable(Of CadStep)
        Do
            Dim middle = AskSpot("Sisesta keskpunkt.")
            Yield middle
            Dim c = middle.Spot
            Dim first = AskSpot("Sisesta kaare alguspunkt.", c, Function(p) Ghosts(DraftCurve.Line(c, p)))
            Yield first
            Dim a = first.Spot
            If c.DistanceTo(a) < 0.0000001 Then
                Say("Punktid on samas kohas.")
                Continue Do
            End If
            Dim made = Function(p As DPoint) DraftCurve.ArcBetween(c, a, If(p.DistanceTo(c) < 0.0000001, a, p), True)
            Dim last = AskSpot("Sisesta kaare lõpp-punkt (kaar läheb vastupäeva).", c, Function(p) Ghosts(made(p)))
            Yield last
            Draw(made(last.Spot), False)
        Loop
    End Function

    Private Iterator Function StepsArcThreePoints() As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Sisesta kaare alguspunkt.")
            Yield first
            Dim a = first.Spot
            Dim last = AskSpot("Sisesta kaare lõpp-punkt.", a, Function(p) Ghosts(DraftCurve.Line(a, p)))
            Yield last
            Dim b = last.Spot
            Dim via = AskSpot("Klõpsa punkti kaarel.", Nothing, Function(p) Ghosts(DraftGeometry.ArcThrough(a, b, p)))
            Yield via
            Dim made = DraftGeometry.ArcThrough(a, b, via.Spot)
            If made Is Nothing Then Say("Punktid on ühel sirgel: kaart ei ole.") Else Draw(made, False)
        Loop
    End Function

    ''' <summary>Poolring läbimõõdu otste järgi, vastupäeva.</summary>
    Private Iterator Function StepsArcDiameter() As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Sisesta kaare alguspunkt.")
            Yield first
            Dim a = first.Spot
            Dim last = AskSpot("Sisesta kaare lõpp-punkt (kaar läheb vastupäeva).", a, Function(p) Ghosts(DraftCurve.ArcBetween(0.5 * (a + p), a, p, True)))
            Yield last
            If a.DistanceTo(last.Spot) < 0.0000001 Then Say("Punktid on samas kohas.") Else Draw(DraftCurve.ArcBetween(0.5 * (a + last.Spot), a, last.Spot, True), False)
        Loop
    End Function

    Private Iterator Function StepsArcAngles() As IEnumerable(Of CadStep)
        Do
            Dim middle = AskSpot("Sisesta keskpunkt.")
            Yield middle
            Dim c = middle.Spot
            Dim size = AskSpotOrValue("Sisesta raadius või klõpsa punkti kaarel.", c, Function(p) Ghosts(DraftCurve.Circle(c, c.DistanceTo(p))), AtDistance(c))
            Yield size
            Dim r = If(size.Gave = StepAnswer.Value, size.Number, c.DistanceTo(size.Spot))
            If r <= 0.0000001 Then
                Say("Mõõt peab olema suurem kui 0.")
                Continue Do
            End If
            Dim first = AskSpotOrValue("Sisesta algusnurk või klõpsa punkti kaarel.", c, Function(p) Ghosts(DraftCurve.Line(c, c + r * (p - c).Unit())), AtAngle(c))
            Yield first
            Dim a0 = If(first.Gave = StepAnswer.Value, first.Number * Math.PI / 180, (first.Spot - c).Angle)
            Dim made = Function(angle As Double)
                           Dim sweep = DraftCurve.Wrap(angle - a0)
                           Return DraftCurve.Arc(c, r, a0, If(sweep < 0.0000001, DraftCurve.TwoPi, sweep))
                       End Function
            Dim last = AskSpotOrValue("Sisesta lõppnurk või klõpsa punkti kaarel (kaar läheb vastupäeva).", c, Function(p) Ghosts(made((p - c).Angle)), AtAngle(c))
            Yield last
            Draw(made(If(last.Gave = StepAnswer.Value, last.Number * Math.PI / 180, (last.Spot - c).Angle)), False)
        Loop
    End Function

    ''' <summary>Mitme kaarega kontuur: jätkub olemasoleva elemendi otsast, iga kaar läheb eelmisest sujuvalt üle.</summary>
    Private Iterator Function StepsArcChain() As IEnumerable(Of CadStep)
        Do
            Dim start As New CadStep With {.Prompt = "Klõpsa olemasoleva joone või kaare otsa, millest kontuur jätkub.", .WantsItem = True, .SnapsOnItem = True,
                .Accept = Function(found) IsDrawnCurve(found) AndAlso Not found.Curve.IsCircle, .Refusal = "Siin ei ole joone ega kaare otsa."}
            Yield start
            Dim source = start.Hit.Curve
            Dim atEnd = start.Spot.DistanceTo(source.B) <= start.Spot.DistanceTo(source.A)
            Dim here = If(atEnd, source.B, source.A)
            Dim heading = If(atEnd, source.Heading(1), -1.0 * source.Heading(0))
            Do
                Dim from = here, direction = heading
                Dim made = Function(p As DPoint)
                               Dim arc = DraftGeometry.TangentArc(from, direction, p)
                               Return If(arc, If((p - from).Dot(direction) > 0.0000001, DraftCurve.Line(from, p), Nothing))
                           End Function
                Dim following = AskSpot("Sisesta kaare lõpp-punkt; järgmine kaar jätkub sealt.", from, Function(p) Ghosts(made(p)))
                Yield following
                Dim part = made(following.Spot)
                If part Is Nothing Then
                    Say("Sinna sujuvat kaart ei ole.")
                    Continue Do
                End If
                Draw(part, False)
                here = part.B
                heading = part.Heading(1)
            Loop
        Loop
    End Function

    ' ---------- punkt, tekst, ellips ----------

    Private Iterator Function StepsPoint() As IEnumerable(Of CadStep)
        Do
            Dim ask = AskSpot("Klõpsa punkti koht.")
            Yield ask
            Dim item = CADability.GeoObject.Point.Construct()
            item.Location = Gp(ask.Spot)
            item.Symbol = PointSymbol.Cross
            PlaceNew(item, False)
        Loop
    End Function

    Private Iterator Function StepsText() As IEnumerable(Of CadStep)
        Dim height = 5.0
        Do
            Dim words As New CadStep With {.Prompt = "Kirjuta tekst ja vajuta Enter.", .WantsWords = True}
            Yield words
            Dim size = AskValue("Sisesta teksti kõrgus (Enter = " & height.ToString("0.###", Globalization.CultureInfo.InvariantCulture) & ").", True)
            Yield size
            If size.Gave = StepAnswer.Value Then
                If size.Number <= 0 Then
                    Say("Mõõt peab olema suurem kui 0.")
                    Continue Do
                End If
                height = size.Number
            End If
            Dim h = height, content = words.Words
            Dim place = AskSpot("Klõpsa teksti algus (vasak alumine nurk).", Nothing, Function(p) BoxSides(p, New DPoint(p.X + 0.75 * h * content.Length, p.Y + h)))
            Yield place
            Dim item = CADability.GeoObject.Text.Construct()
            cad.CadFrame.Project.SetDefaults(item)
            ' Uuel projektil ei ole teksti stiili: ilma kirjastiilita jääks CADability tekst arvutamata.
            If String.IsNullOrEmpty(item.Font) Then item.Font = "Arial"
            item.TextString = content
            item.SetDirections(GeoVector.XAxis, GeoVector.YAxis)
            item.TextSize = h
            item.Location = Gp(place.Spot)
            item.Alignment = CADability.GeoObject.Text.AlignMode.Baseline
            item.LineAlignment = CADability.GeoObject.Text.LineAlignMode.Left
            StyleDrawn(item)
            DrawingModel.Add(item)
            lastStructureCount = -1
        Loop
    End Function

    ''' <summary>Olemasoleva teksti muutmine.</summary>
    Private Iterator Function StepsEditText() As IEnumerable(Of CadStep)
        Do
            Dim pick As New CadStep With {.Prompt = "Vali tekst, mida muuta.", .WantsSet = True, .Accept = Function(found) TypeOf found.Item Is CADability.GeoObject.Text}
            Yield pick
            Dim item = TryCast(pick.Hits(0).Item, CADability.GeoObject.Text)
            If item Is Nothing Then Continue Do
            Dim words As New CadStep With {.Prompt = "Kirjuta uus tekst ja vajuta Enter.", .WantsWords = True, .Holds = True}
            exactBoxNext = item.TextString
            Yield words
            AsOneStep(Sub() item.TextString = words.Words)
        Loop
    End Function

    Private exactBoxNext As String

    Private Iterator Function StepsEllipse() As IEnumerable(Of CadStep)
        Do
            Dim middle = AskSpot("Sisesta keskpunkt.")
            Yield middle
            Dim c = middle.Spot
            Dim first = AskSpotOrValue("Sisesta esimene raadius või klõpsa selle otsa.", c, Function(p) Ghosts(DraftCurve.Line(c, p)), AtLength(c, New DPoint(1, 0)))
            Yield first
            Dim major = If(first.Gave = StepAnswer.Value, New DPoint(first.Number, 0), first.Spot - c)
            If major.Size < 0.0000001 Then
                Say("Mõõt peab olema suurem kui 0.")
                Continue Do
            End If
            Dim n = major.Unit().Left()
            Dim outline = Function(b As Double) Enumerable.Range(0, 48).Select(Function(index)
                                                                                 Dim t0 = index * Math.PI / 24, t1 = (index + 1) * Math.PI / 24
                                                                                 Return DraftCurve.Line(c + Math.Cos(t0) * major + (b * Math.Sin(t0)) * n, c + Math.Cos(t1) * major + (b * Math.Sin(t1)) * n)
                                                                             End Function)
            Dim second = AskSpotOrValue("Sisesta teine raadius või klõpsa punkti.", c, Function(p) outline((p - c).Dot(n)), AtLength(c, n))
            second.IgnoresOrtho = True
            Yield second
            Dim minor = Math.Abs(If(second.Gave = StepAnswer.Value, second.Number, (second.Spot - c).Dot(n)))
            If minor < 0.0000001 Then
                Say("Mõõt peab olema suurem kui 0.")
                Continue Do
            End If
            Dim item = Ellipse.Construct()
            Dim a = If(major.Size >= minor, major, minor * n), b2 = If(major.Size >= minor, minor * n, -1.0 * major)
            item.SetEllipseCenterAxis(Gp(c), New GeoVector(a.X, a.Y, 0), New GeoVector(b2.X, b2.Y, 0))
            PlaceNew(item, False)
        Loop
    End Function

    ' ---------- nurgad ja sälgud ----------

    ''' <summary>Paneb nurga töötluse joonisele: kaks elementi lühenevad, uued elemendid tulevad vahele.</summary>
    Private Sub ApplyCorner(first As Piece, second As Piece, result As CornerResult)
        Dim changes As New List(Of Reshaped)
        ' Pooled murdjoonest: suund võib olla pööratud, aga kuju on sama.
        If second.Found Then
            changes.Add(New Reshaped(first, result.First))
            changes.Add(New Reshaped(second, result.Second))
        Else
            changes.Add(New Reshaped(first, result.First, result.Second))
        End If
        RememberCorner(Rework(changes, result.Added))
    End Sub

    ''' <summary>
    ''' Nurgakäsk. sizes: mõõtude küsimused; byElements: elemendid klõpsatakse ükshaaval (järjekord loeb), muidu sobib klõps nurgas;
    ''' undercut: enne klõpsu saab sisestada vabastusringi läbimõõdu.
    ''' </summary>
    Private Iterator Function StepsCorner(sizes As String(), byElements As Boolean, undercut As Boolean, work As Func(Of Double(), Double, DraftCurve, DPoint, DraftCurve, DPoint, CornerResult)) As IEnumerable(Of CadStep)
        Dim values(sizes.Length - 1) As Double
        For index = 0 To sizes.Length - 1
            Do
                Dim size = AskValue(sizes(index))
                Yield size
                values(index) = size.Number
                If size.Number > 0 Then Exit Do
                Say("Mõõt peab olema suurem kui 0.")
            Loop
        Next
        Dim hole = 0.0
        Dim fits = Function(given As List(Of Double)) given.Count <= values.Length AndAlso given.All(Function(value) value > 0)
        Dim spread = Function(given As List(Of Double)) Enumerable.Range(0, values.Length).Select(Function(index) given(Math.Min(index, given.Count - 1))).ToArray()
        ' Eelvaade näitab juba trükitud, veel kinnitamata mõõtu.
        Dim sizesNow = Function() As Double()
                           Dim given = If(undercut, Nothing, RunningSteps()?.TypedNumbers())
                           Return If(given IsNot Nothing AndAlso fits(given), spread(given), values)
                       End Function
        Do
            Dim ring = hole
            Dim first As New CadStep With {.Accept = AddressOf IsDrawnCurve, .Refusal = "Siin ei ole joonise nurka ega elementi.", .WantsValue = undercut,
                .CornerPreview = Function(one, spotOne, two, spotTwo) If(two.Found, work(sizesNow(), ring, one.Curve, spotOne, two.Curve, spotTwo), Nothing)}
            If byElements Then
                first.WantsItem = True
                first.Prompt = If(undercut, "Klõpsa 1. elementi või sisesta vabastusringi läbimõõt.", "Klõpsa 1. elementi.")
            Else
                first.WantsCorner = True
                first.Prompt = If(undercut, "Klõpsa nurka või 1. elementi või sisesta vabastusringi läbimõõt.", "Klõpsa nurka või 1. elementi.")
            End If
            ' Uus raadius või faas käsu ajal: trüki arv ja jätka klõpsamist (vabastusringiga käskudel on arv ringi läbimõõt).
            If Not undercut Then
                first.WantsSeveral = True
                first.Lead = String.Join(" ", values.Select(Function(value) Mm(value)))
            End If
            Yield first
            If first.Gave = StepAnswer.Value AndAlso Not undercut Then
                If fits(first.Numbers) Then values = spread(first.Numbers) Else Say(If(first.Numbers.Count > values.Length, "Siin on vaja ühte arvu.", "Mõõt peab olema suurem kui 0."))
                Continue Do
            End If
            If first.Gave = StepAnswer.Value Then
                hole = Math.Max(0, first.Number)
                Report(DxfSorter.UiText.Translate("Vabastusring") & " Ø" & Mm(hole))
                Continue Do
            End If
            Dim other = first.Other, otherSpot = first.OtherSpot
            If first.Gave = StepAnswer.Item Then
                Dim second As CadStep
                Do
                    second = AskItem("Klõpsa 2. elementi.", Function(found) IsDrawnCurve(found) AndAlso Not found.Same(first.Hit), "Siin ei ole teist elementi.")
                    second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
                    second.CornerPreview = Function(two, spotTwo, unused, unusedSpot) work(sizesNow(), ring, first.Hit.Curve, first.Spot, two.Curve, spotTwo)
                    If Not undercut Then
                        second.WantsSeveral = True
                        second.Lead = String.Join(" ", values.Select(Function(value) Mm(value)))
                    End If
                    Yield second
                    If second.Gave <> StepAnswer.Value Then Exit Do
                    If fits(second.Numbers) Then values = spread(second.Numbers) Else Say(If(second.Numbers.Count > values.Length, "Siin on vaja ühte arvu.", "Mõõt peab olema suurem kui 0."))
                Loop
                other = second.Hit
                otherSpot = second.Spot
            End If
            Dim result = work(values, ring, first.Hit.Curve, first.Spot, other.Curve, otherSpot)
            If result.Problem <> "" Then Say(result.Problem) Else ApplyCorner(first.Hit, other, result)
        Loop
    End Function

    Private Function CornerFillet() As IEnumerable(Of CadStep)
        Return StepsCorner({"Sisesta ümarduse raadius."}, False, False, Function(v, hole, a, pa, b, pb) DraftCorners.Fillet(a, pa, b, pb, v(0)))
    End Function

    Private Function CornerBevel() As IEnumerable(Of CadStep)
        Return StepsCorner({"Sisesta faasi kaugus nurgast."}, False, False, Function(v, hole, a, pa, b, pb) DraftCorners.Bevel(a, pa, b, pb, v(0), v(0)))
    End Function

    Private Function CornerBevelTwo() As IEnumerable(Of CadStep)
        Return StepsCorner({"Sisesta faasi kaugus nurgast 1. elemendil.", "Sisesta faasi kaugus nurgast 2. elemendil."}, True, False, Function(v, hole, a, pa, b, pb) DraftCorners.Bevel(a, pa, b, pb, v(0), v(1)))
    End Function

    Private Function CornerRelief() As IEnumerable(Of CadStep)
        Return StepsCorner({"Sisesta leevenduse läbimõõt."}, False, False, Function(v, hole, a, pa, b, pb) DraftCorners.Relief(a, pa, b, pb, v(0)))
    End Function

    Private Function CornerNotch() As IEnumerable(Of CadStep)
        Return StepsCorner({"Sisesta väljalõike sügavus 1. elemendil.", "Sisesta väljalõike sügavus 2. elemendil."}, True, True, Function(v, hole, a, pa, b, pb) DraftCorners.Notch(a, pa, b, pb, v(0), v(1), hole))
    End Function

    Private Function CornerSquare() As IEnumerable(Of CadStep)
        Return StepsCorner({"Sisesta väljalõike sügavus."}, False, True, Function(v, hole, a, pa, b, pb) DraftCorners.Notch(a, pa, b, pb, v(0), v(0), hole))
    End Function

    ''' <summary>Sälk elemendi serval: ristkülik (kõrgus, laius) või kolmnurk (kõrgus, tipunurk).</summary>
    Private Iterator Function StepsSideNotch(triangle As Boolean) As IEnumerable(Of CadStep)
        Dim height, second As Double
        Do
            Dim ask = AskValue("Sisesta sälgu kõrgus.")
            Yield ask
            height = ask.Number
            If height > 0 Then Exit Do
            Say("Mõõt peab olema suurem kui 0.")
        Loop
        Do
            Dim ask = AskValue(If(triangle, "Sisesta kolmnurga tipunurk (kraadides).", "Sisesta sälgu laius."))
            Yield ask
            second = ask.Number
            If second > 0 AndAlso (Not triangle OrElse second < 180) Then Exit Do
            Say(If(triangle, "Nurk peab olema 0 ja 180 kraadi vahel.", "Mõõt peab olema suurem kui 0."))
        Loop
        Dim hole = 0.0
        Do
            Dim ring = hole
            Dim work = Function(found As Piece, spot As DPoint) As CornerResult
                           Dim inward = InwardFrom(found, spot)
                           Return If(triangle, DraftCorners.TriangleNotch(found.Curve, spot, inward, height, second, ring), DraftCorners.SideNotch(found.Curve, spot, inward, height, second, ring))
                       End Function
            Dim place As New CadStep With {.Prompt = "Klõpsa sälgu keskkohta elemendil või sisesta vabastusringi läbimõõt.", .WantsItem = True, .SnapsOnItem = True, .WantsValue = True,
                .Accept = AddressOf IsDrawnCurve, .Refusal = "Siin ei ole joonise elementi."}
            place.Preview = Function(p)
                                Dim found = PieceNear(p, PixelsToMm(10), place.Accept)
                                If Not found.Found Then Return Ghosts()
                                Dim outcome = work(found, p)
                                Return If(outcome.Problem = "", outcome.Added, New List(Of DraftCurve))
                            End Function
            Yield place
            If place.Gave = StepAnswer.Value Then
                hole = Math.Max(0, place.Number)
                Report(DxfSorter.UiText.Translate("Vabastusring") & " Ø" & Mm(hole))
                Continue Do
            End If
            Dim result = work(place.Hit, place.Spot)
            If result.Problem <> "" Then Say(result.Problem) Else ApplyCorner(place.Hit, Nothing, result)
        Loop
    End Function

    ' ---------- samakaugus ----------

    Private Iterator Function StepsEquidistant() As IEnumerable(Of CadStep)
        Do
            Dim ask = AskValue("Sisesta samakauguse vahe.")
            Yield ask
            If ask.Number <= 0 Then
                Say("Mõõt peab olema suurem kui 0.")
                Continue Do
            End If
            Dim gap = ask.Number
            Do
                Dim pick As New CadStep With {.Prompt = "Vali kontuur.", .WantsItem = True, .WholeContour = True, .Accept = AddressOf IsDrawnCurve, .Refusal = "Siin ei ole kontuuri."}
                Yield pick
                Dim members = ContourOf(pick.Hit).Select(Function(found) found.Curve).ToList()
                Dim ordered = DraftContours.Ordered(members)
                Dim closed = ordered IsNot Nothing
                If Not closed Then ordered = DraftContours.Chain(members)
                If ordered Is Nothing Then
                    Say("See kontuur hargneb: samakaugust ei saa teha.")
                    Continue Do
                End If
                Dim made = Function(p As DPoint) As List(Of DraftCurve)
                               Dim side As Double
                               If closed Then
                                   Dim left = DraftContours.SignedArea(ordered) > 0
                                   side = If(DraftContours.Contains(ordered, p) = left, gap, -gap)
                               Else
                                   Dim near = ordered.OrderBy(Function(part) part.Distance(p)).First()
                                   Dim t = near.Locate(p)
                                   side = If((p - near.At(t)).Dot(near.Heading(t).Left()) >= 0, gap, -gap)
                               End If
                               Return DraftContours.Offset(ordered, side, closed)
                           End Function
                Dim place As New CadStep With {.Prompt = "Klõpsa poolt, kuhu samakaugus läheb.", .WantsSpot = True, .FreeSpot = True, .Chosen = members, .Preview = Function(p) If(made(p), New List(Of DraftCurve))}
                Yield place
                Dim result = made(place.Spot)
                If result Is Nothing Then Say("Selle vahega kaoks osa kontuurist. Proovi väiksemat arvu.") Else Draw(result, False)
            Loop
        Loop
    End Function

    ' ---------- augud ----------

    Private Shared Function SlotShape(width As Double, length As Double, radians As Double, c As DPoint) As List(Of DraftCurve)
        Dim u = DPoint.Polar(radians), n = u.Left(), r = width / 2, half = Math.Max(0, length / 2 - r)
        If half < 0.0000001 Then Return New List(Of DraftCurve) From {DraftCurve.Circle(c, r)}
        Dim a = c - half * u, b = c + half * u
        Return New List(Of DraftCurve) From {DraftCurve.Line(a - r * n, b - r * n), DraftCurve.ArcBetween(b, b - r * n, b + r * n, True), DraftCurve.Line(b + r * n, a + r * n), DraftCurve.ArcBetween(a, a + r * n, a - r * n, True)}
    End Function

    Private Shared Function PlateShape(width As Double, height As Double, corner As Double, radians As Double, c As DPoint) As List(Of DraftCurve)
        Dim r = Math.Min(corner, Math.Min(width, height) / 2)
        Dim x = width / 2, y = height / 2
        Dim result As New List(Of DraftCurve)
        If r < 0.0000001 Then
            result = BoxSides(New DPoint(-x, -y), New DPoint(x, y))
        Else
            Dim line = Sub(a As DPoint, b As DPoint)
                           If a.DistanceTo(b) > 0.0000001 Then result.Add(DraftCurve.Line(a, b))
                       End Sub
            line(New DPoint(-x + r, -y), New DPoint(x - r, -y))
            result.Add(DraftCurve.Arc(New DPoint(x - r, -y + r), r, -Math.PI / 2, Math.PI / 2))
            line(New DPoint(x, -y + r), New DPoint(x, y - r))
            result.Add(DraftCurve.Arc(New DPoint(x - r, y - r), r, 0, Math.PI / 2))
            line(New DPoint(x - r, y), New DPoint(-x + r, y))
            result.Add(DraftCurve.Arc(New DPoint(-x + r, y - r), r, Math.PI / 2, Math.PI / 2))
            line(New DPoint(-x, y - r), New DPoint(-x, -y + r))
            result.Add(DraftCurve.Arc(New DPoint(-x + r, -y + r), r, Math.PI, Math.PI / 2))
        End If
        Dim move = DraftMove.Turn(New DPoint(0, 0), radians).Followed(DraftMove.Shift(c))
        Return result.Select(Function(curve) curve.Moved(move)).ToList()
    End Function

    ''' <summary>Augu kuju, mida aukude käsud paigutavad: ümar, piluauk või ristkülik (viimati määratud jääb meelde).</summary>
    Private holeKind As Integer
    Private holeWidth As Double = 10
    Private holeLength As Double = 30
    Private holeCorner As Double
    Private holeAngle As Double

    Private Function HoleAt(c As DPoint, Optional turn As Double = 0) As List(Of DraftCurve)
        Dim angle = holeAngle * Math.PI / 180 + turn
        Select Case holeKind
            Case 1 : Return SlotShape(holeWidth, holeLength, angle, c)
            Case 2 : Return PlateShape(holeLength, holeWidth, holeCorner, angle, c)
            Case Else : Return New List(Of DraftCurve) From {DraftCurve.Circle(c, holeWidth / 2)}
        End Select
    End Function

    Private Function HoleName() As String
        Select Case holeKind
            Case 1 : Return DxfSorter.UiText.Translate("Piluauk") & " " & Mm(holeLength) & " × " & Mm(holeWidth)
            Case 2 : Return DxfSorter.UiText.Translate("Ristkülikauk") & " " & Mm(holeLength) & " × " & Mm(holeWidth)
            Case Else : Return DxfSorter.UiText.Translate("Ümar auk") & " Ø" & Mm(holeWidth)
        End Select
    End Function

    ''' <summary>Küsib augu mõõdud (kind: 0 ümar, 1 piluauk, 2 ristkülik) ja siis kohad.</summary>
    Private Iterator Function StepsHole(kind As Integer) As IEnumerable(Of CadStep)
        Dim questions As New List(Of (Text As String, Apply As Func(Of Double, Boolean), Fallback As Double?))
        Dim positive = Function(value As Double, take As Action(Of Double)) As Boolean
                           If value <= 0 Then Return False
                           take(value)
                           Return True
                       End Function
        If kind = 0 Then
            questions.Add(("Sisesta augu läbimõõt.", Function(value) positive(value, Sub(one) holeWidth = one), Nothing))
        Else
            questions.Add((If(kind = 1, "Sisesta piluaugu pikkus (otsast otsani).", "Sisesta augu laius (X-suunas)."), Function(value) positive(value, Sub(one) holeLength = one), Nothing))
            questions.Add((If(kind = 1, "Sisesta piluaugu laius.", "Sisesta augu kõrgus (Y-suunas)."), Function(value) positive(value, Sub(one) holeWidth = one), Nothing))
            If kind = 2 Then questions.Add(("Sisesta nurga raadius (Enter = 0).", Function(value)
                                                                                   If value < 0 Then Return False
                                                                                   holeCorner = value
                                                                                   Return True
                                                                               End Function, 0.0))
            questions.Add(("Sisesta kaldenurk (Enter = 0).", Function(value)
                                                                holeAngle = value
                                                                Return True
                                                            End Function, 0.0))
        End If
        holeAngle = 0
        Dim paired = False
        For Each question In questions
            If paired Then
                ' Laius ja kõrgus tulid korraga (40x20).
                paired = False
                Continue For
            End If
            Do
                Dim ask = AskValue(question.Text, question.Fallback.HasValue)
                ask.WantsPair = kind > 0 AndAlso question.Text = questions(0).Text
                Yield ask
                If ask.WantsPair AndAlso ask.Gave = StepAnswer.Value AndAlso ask.Numbers.Count = 2 Then
                    paired = ask.Numbers.All(Function(value) value > 0) AndAlso question.Apply(ask.Numbers(0)) AndAlso questions(1).Apply(ask.Numbers(1))
                    If paired Then Exit Do
                    Say("Mõõt peab olema suurem kui 0.")
                    Continue Do
                End If
                If question.Apply(If(ask.Gave = StepAnswer.Blank, question.Fallback.GetValueOrDefault(), ask.Number)) Then Exit Do
                Say("Mõõt peab olema suurem kui 0.")
            Loop
        Next
        holeKind = kind
        If kind = 1 AndAlso holeLength < holeWidth Then
            Dim keep = holeLength
            holeLength = holeWidth
            holeWidth = keep
        End If
        Report(HoleName())
        Do
            Dim place = AskSpot("Klõpsa augu keskkohta. Aukude rida, ring ja ruudustik kasutavad sama auku.", Nothing, Function(p) HoleAt(p))
            Yield place
            Draw(HoleAt(place.Spot), False)
        Loop
    End Function

    ''' <summary>Täisarv alates 1 (aukude arv). Tagastab 0, kui arv ei sobi.</summary>
    Private Shared Function Whole(value As Double) As Integer
        Return If(value >= 1 AndAlso value <= 2000 AndAlso value = Math.Floor(value), CInt(value), 0)
    End Function

    Private Iterator Function StepsHoleRow() As IEnumerable(Of CadStep)
        Do
            Report(HoleName())
            Dim first = AskSpot("Klõpsa esimese augu keskkohta (auk: " & HoleName() & ").", Nothing, Function(p) HoleAt(p))
            Yield first
            Dim a = first.Spot
            Dim many = AskValue("Sisesta aukude arv.")
            Yield many
            Dim count = Whole(many.Number)
            If count < 2 Then
                Say("Aukude arv on täisarv alates 2.")
                Continue Do
            End If
            Dim line = Function(pace As DPoint) Enumerable.Range(0, count).SelectMany(Function(index) HoleAt(a + index * pace))
            Dim gap = AskSpotOrValue("Sisesta aukude samm või klõpsa viimase augu keskkohta.", a, Function(p) line((1.0 / (count - 1)) * (p - a)), AtDistance(a, count - 1))
            Yield gap
            Dim shift As DPoint
            If gap.Gave = StepAnswer.Spot Then
                shift = (1.0 / (count - 1)) * (gap.Spot - a)
            Else
                Dim length = gap.Number
                Dim turn = AskSpotOrValue("Sisesta rea nurk X-telje suhtes või klõpsa suunda (Enter = 0).", a, Function(p) line(length * (p - a).Unit()), AtAngle(a))
                turn.WantsBlank = True
                Yield turn
                shift = length * If(turn.Gave = StepAnswer.Spot, (turn.Spot - a).Unit(), DPoint.Polar(If(turn.Gave = StepAnswer.Value, turn.Number, 0) * Math.PI / 180))
            End If
            If shift.Size < 0.0000001 Then Say("Samm peab olema nullist erinev.") Else Draw(line(shift), False)
        Loop
    End Function

    Private Iterator Function StepsHoleCircle() As IEnumerable(Of CadStep)
        Do
            Dim middle = AskSpot("Klõpsa auguringi keskpunkti (auk: " & HoleName() & ").")
            Yield middle
            Dim c = middle.Spot
            Dim many = AskValue("Sisesta aukude arv.")
            Yield many
            Dim count = Whole(many.Number)
            If count < 2 Then
                Say("Aukude arv on täisarv alates 2.")
                Continue Do
            End If
            Dim first = AskSpotOrValue("Sisesta algusnurk või klõpsa suunda (Enter = 0).", c, placeFor:=AtAngle(c))
            first.WantsBlank = True
            Yield first
            Dim a0 = If(first.Gave = StepAnswer.Spot, (first.Spot - c).Angle, If(first.Gave = StepAnswer.Value, first.Number, 0) * Math.PI / 180)
            Dim last = AskValue("Sisesta lõppnurk, vastupäeva (Enter = täisring).", True)
            Yield last
            Dim sweep = If(last.Gave = StepAnswer.Blank, DraftCurve.TwoPi, last.Number * Math.PI / 180 - a0)
            ' Vastupäeva nagu kaared: 270 kuni 90 kraadi käib üle nulli.
            If sweep < -0.0000001 Then sweep = DraftCurve.Wrap(sweep)
            If Math.Abs(sweep) < 0.0000001 Then
                Say("Lõppnurk peab olema algusnurgast erinev.")
                Continue Do
            End If
            Dim full = Math.Abs(Math.Abs(sweep) - DraftCurve.TwoPi) < 0.0000001
            Dim pace = sweep / If(full, count, count - 1)
            Dim made = Function(radius As Double) Enumerable.Range(0, count).SelectMany(Function(index) HoleAt(c + DPoint.Polar(a0 + index * pace, radius), If(holeKind = 0, 0, a0 + index * pace)))
            Dim size = AskSpotOrValue("Sisesta auguringi raadius või klõpsa punkti ringil.", c, Function(p) made(c.DistanceTo(p)), AtDistance(c))
            Yield size
            Dim r = If(size.Gave = StepAnswer.Value, size.Number, c.DistanceTo(size.Spot))
            If r <= 0.0000001 Then Say("Mõõt peab olema suurem kui 0.") Else Draw(made(r), False)
        Loop
    End Function

    Private Iterator Function StepsHoleGrid() As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Klõpsa esimese augu keskkohta (auk: " & HoleName() & ").", Nothing, Function(p) HoleAt(p))
            Yield first
            Dim a = first.Spot
            Dim across = AskValue("Sisesta aukude arv reas.")
            Yield across
            Dim gapX = AskValue("Sisesta aukude samm reas.")
            Yield gapX
            Dim up = AskValue("Sisesta ridade arv.")
            Yield up
            Dim gapY = AskValue("Sisesta ridade vahe.")
            Yield gapY
            Dim columns = Whole(across.Number), rows = Whole(up.Number)
            If columns < 1 OrElse rows < 1 OrElse columns * rows > 5000 OrElse Math.Abs(gapX.Number) < 0.0000001 OrElse Math.Abs(gapY.Number) < 0.0000001 Then
                Say("Arvud peavad olema täisarvud alates 1 ja vahed nullist erinevad.")
                Continue Do
            End If
            Dim made = Function(angle As Double)
                           Dim u = DPoint.Polar(angle), n = u.Left()
                           Return Enumerable.Range(0, rows).SelectMany(Function(line) Enumerable.Range(0, columns).SelectMany(Function(index) HoleAt(a + (index * gapX.Number) * u + (line * gapY.Number) * n)))
                       End Function
            Dim turn = AskSpotOrValue("Sisesta ruudustiku nurk X-telje suhtes või klõpsa suunda (Enter = 0).", a, Function(p) made((p - a).Angle), AtAngle(a))
            turn.WantsBlank = True
            Yield turn
            Draw(made(If(turn.Gave = StepAnswer.Spot, (turn.Spot - a).Angle, If(turn.Gave = StepAnswer.Value, turn.Number, 0) * Math.PI / 180)), False)
        Loop
    End Function
End Class
