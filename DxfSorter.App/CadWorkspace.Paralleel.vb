Imports System.Collections.Generic
Imports System.Linq
Imports CADability
Imports DxfSorter.Drafting

' 1.37.0: paralleeljoon täpselt nii, nagu see käib tema 2D CAD-is (seal 25.12.2026 päriselt läbi tehtud):
'   1. "Vali sirge"                         hiire all olev joon värvub; klõps valib
'   2. "Sisesta kaugus või klõpsa punkti"   valge eelvaade käib hiirega kaasas; arv + Enter viib eelvaate täpsele kaugusele
'   3. "Klõpsa poolt ... või sisesta järgmine kaugus"  eelvaade hüppab hiirega ühelt poolt teisele; klõps paneb kõik paika
' Mitu paralleeli korraga: 10 20 30 (tühikuga) või kaugused üksteise järel; kõik mõõdetakse samast algsest joonest. Enter ilma arvuta
' paneb paralleelid sellele poole, kus hiir parasjagu on. Käsk algab otsast peale, kuni Lõpp (Esc).
' 1.39.0 (Jüri 25.12.2026: "kui ma määran selle paralleelne joon 150, siis see 150 võiks olla niikaua aktiivne, kui mul vaja, ja kui ma
' vajutan esc, siis vabastaks selle"): sisestatud kaugus jääb kehtima. Järgmised paralleelid tulevad ühe klõpsuga: eelvaade on sellel
' pool joont, kus hiir on. Uus arv muudab kaugust, Esc lõpetab ja unustab selle.
Partial Friend NotInheritable Class CadWorkspace

    Private Iterator Function StepsParallel(aux As Boolean) As IEnumerable(Of CadStep)
        Dim kept As New List(Of Double)
        ' Just pandud jooned: samas kohas uuesti klõpsates on aluseks ikka esialgne joon, mitte hiire alla tekkinud uus.
        Dim fresh As New List(Of DraftCurve)
        Dim placedAt As DPoint
        Dim isFresh = Function(found As Piece) fresh.Any(Function(one) DraftOverlap.Lies(one, found.Curve) AndAlso (found.Guide OrElse DraftOverlap.Lies(found.Curve, one)))
        Do
            Dim held = kept.ToList()
            ' Trükitud uus kaugus on eelvaates kohe näha.
            Dim shown = Function() If(RunningSteps()?.TypedNumbers(), held)
            Dim shifted = Function(from As DraftCurve, p As DPoint) shown().Select(Function(value) from.Offset(If((p - from.A).Dot(from.Heading(0).Left()) < 0, -value, value)))
            Dim pick = AskItem(If(held.Count = 0, "Vali sirge, millega paralleelset vajad, või sisesta kaugus kohe.", "Vii hiir sirge kõrvale sellele poole, kuhu paralleel läheb, ja klõpsa. Uus arv muudab kaugust, Esc lõpetab."),
                               Function(found) IsStraight(found) AndAlso (aux OrElse Not found.Guide) AndAlso Not isFresh(found),
                               If(aux, "Siin ei ole sirget.", "Siin ei ole joonise sirget. Abijoonega paralleelse abijoone jaoks kasuta vasaku riba nuppu Paralleelne kaugusel."))
            pick.WantsSeveral = True
            pick.Following = Sub(p) If fresh.Count > 0 AndAlso p.DistanceTo(placedAt) > PixelsToMm(14) Then fresh.Clear()
            pick.Lead = String.Join(" ", held.Select(Function(value) Mm(value)))
            If held.Count > 0 Then
                pick.Grip = 40
                pick.Preview = Function(p)
                                   Dim over = RunningSteps().Hover
                                   Return If(over.Found, shifted(over.Curve, RunningSteps().RawPointer), NoCurves)
                               End Function
                pick.Reading = Function(action) If(action.Hover.Found, shown().Select(Function(value) Mm(Math.Abs(value))).ToList(), Nothing)
            End If
            Yield pick
            If pick.Gave = StepAnswer.Value Then
                Dim given = pick.Numbers.Where(Function(value) Math.Abs(value) > 0.0000001).ToList()
                If given.Count = 0 Then Say("Kaugus peab olema nullist erinev.") Else kept = given
                Continue Do
            End If
            Dim source = pick.Hit.Curve
            If held.Count > 0 Then
                placedAt = pick.Spot
                fresh.AddRange(DrawParallels(shifted(source, pick.Spot).ToList(), aux))
                Continue Do
            End If
            Dim n = source.Heading(0).Left()
            Dim gap = Function(p As DPoint) (p - source.A).Dot(n)
            Dim far As New CadStep With {.Prompt = "Sisesta kaugus või klõpsa punkti, mida paralleel läbib.", .WantsSpot = True, .WantsValue = True, .WantsSeveral = True, .NumberFirst = True,
                .Chosen = New List(Of DraftCurve) From {source}, .Preview = Function(p)
                                                                                          Dim several = RunningSteps()?.TypedNumbers()
                                                                                          If several IsNot Nothing AndAlso several.Count > 1 Then Return several.Where(Function(value) Math.Abs(value) > 0.0000001).Select(Function(value) source.Offset(If(gap(p) < 0, -value, value)))
                                                                                          Return Ghosts(If(Math.Abs(gap(p)) < 0.0000001, Nothing, source.Offset(gap(p))))
                                                                                      End Function,
                .Reading = Function(action) {Mm(Math.Abs(gap(action.Pointer)))}, .PlaceFor = Function(value, mouse) source.A + (If(gap(mouse) < 0, -value, value)) * n}
            Yield far
            If far.Gave = StepAnswer.Spot Then
                If Math.Abs(gap(far.Spot)) < 0.0000001 Then
                    Say("Punkt on samal sirgel.")
                Else
                    DrawParallels({source.Offset(gap(far.Spot))}, aux)
                End If
                Continue Do
            End If
            Dim distances = far.Numbers.Where(Function(value) Math.Abs(value) > 0.0000001).ToList()
            If distances.Count = 0 Then
                Say("Kaugus peab olema nullist erinev.")
                Continue Do
            End If
            Do
                Dim list = distances.ToList()
                Dim sided = Function(p As DPoint) list.Select(Function(value) source.Offset(If(gap(p) < 0, -value, value)))
                Dim side As New CadStep With {.Prompt = "Klõpsa poolt, kuhu paralleel läheb, või sisesta järgmine kaugus.", .WantsSpot = True, .FreeSpot = True, .WantsSeveral = True, .WantsBlank = True,
                    .Chosen = New List(Of DraftCurve) From {source}, .Preview = Function(p) sided(p), .Reading = Function(action) list.Select(Function(value) Mm(Math.Abs(value))).ToList()}
                Yield side
                If side.Gave = StepAnswer.Value Then
                    distances.AddRange(side.Numbers.Where(Function(value) Math.Abs(value) > 0.0000001))
                    Continue Do
                End If
                Dim place = If(side.Gave = StepAnswer.Spot, side.Spot, If(RunningSteps()?.RawPointer, source.A + n))
                placedAt = place
                fresh.Clear()
                fresh.AddRange(DrawParallels(sided(place).ToList(), aux))
                kept = distances.ToList()
                Exit Do
            Loop
        Loop
    End Function

    ' Paneb joonisele ainult need paralleelid, mida seal veel ei ole (topeltjoont lõikaks laser kaks korda). Tagastab pandud jooned.
    Private Function DrawParallels(wanted As IList(Of DraftCurve), aux As Boolean) As List(Of DraftCurve)
        Dim known = AllPieces().Where(Function(found) found.Curve IsNot Nothing AndAlso found.Guide = aux).Select(Function(found) found.Curve).ToList()
        Dim missing = wanted.Where(Function(curve) Not known.Any(Function(one) If(aux, DraftOverlap.Lies(curve, one) OrElse DraftOverlap.Lies(one, curve), DraftOverlap.Lies(curve, one)))).ToList()
        If missing.Count > 0 Then Draw(missing, aux)
        If missing.Count < wanted.Count Then Say("See joon on juba olemas.")
        Return missing
    End Function

    ' ---------- abijooned, millel joonisel samasugust joont ei ole ----------

    ''' <summary>Horisontaalne või vertikaalne abijoon: läbi punkti või antud Y / X kõrgusel.</summary>
    Private Iterator Function StepsGuideAxis(horizontal As Boolean) As IEnumerable(Of CadStep)
        Dim along = If(horizontal, New DPoint(1, 0), New DPoint(0, 1))
        Do
            Dim ask = AskSpotOrValue(If(horizontal, "Klõpsa punkti, mida abijoon läbib, või sisesta Y.", "Klõpsa punkti, mida abijoon läbib, või sisesta X."),
                                     preview:=Function(p) Ghosts(DraftCurve.Line(p - AuxReach * along, p + AuxReach * along)),
                                     placeFor:=Function(value, mouse) If(horizontal, New DPoint(mouse.X, value), New DPoint(value, mouse.Y)))
            Yield ask
            Dim place = If(ask.Gave = StepAnswer.Spot, ask.Spot, If(horizontal, New DPoint(0, ask.Number), New DPoint(ask.Number, 0)))
            Draw(DraftCurve.Line(place - along, place + along), True)
        Loop
    End Function

    ''' <summary>Abijoon punktist nurga all teise elemendi suhtes.</summary>
    Private Iterator Function StepsGuideToLine() As IEnumerable(Of CadStep)
        Do
            Dim start = AskSpot("Klõpsa punkti, mida abijoon läbib.")
            Yield start
            Dim base = AskItem("Vali sirge, mille suhtes nurk on.", AddressOf IsStraight, "Siin ei ole sirget.")
            Yield base
            Dim heading = base.Hit.Curve.Heading(0)
            Dim turn = AskValue("Sisesta nurk sirge suhtes (kraadides, vastupäeva).")
            turn.Chosen = New List(Of DraftCurve) From {base.Hit.Curve}
            Yield turn
            Dim direction = DPoint.Polar(heading.Angle + turn.Number * Math.PI / 180)
            Draw(DraftCurve.Line(start.Spot - direction, start.Spot + direction), True)
        Loop
    End Function

    ''' <summary>Jagav abijoon: risti kahe punkti vahele; tegur 0,5 on keskel, 0,2 viiendikul esimesest punktist.</summary>
    Private Iterator Function StepsGuideDivide() As IEnumerable(Of CadStep)
        Dim factor = 0.5
        Do
            Dim first = AskSpotOrValue("Klõpsa esimest punkti või sisesta jagamistegur 0 kuni 1 (praegu " & factor.ToString("0.###", Globalization.CultureInfo.InvariantCulture) & ").", pointFirst:=True)
            Yield first
            If first.Gave = StepAnswer.Value Then
                If first.Number <= 0 OrElse first.Number >= 1 Then Say("Tegur peab olema 0 ja 1 vahel.") Else factor = first.Number
                Continue Do
            End If
            Dim chosen = factor, a = first.Spot
            Dim across = Function(b As DPoint)
                             Dim middle = a + chosen * (b - a)
                             Dim n = (b - a).Unit().Left()
                             Return DraftCurve.Line(middle - AuxReach * n, middle + AuxReach * n)
                         End Function
            Dim second = AskSpot("Klõpsa teist punkti.", a, Function(p) Ghosts(DraftCurve.Line(a, p), across(p)))
            Yield second
            If a.DistanceTo(second.Spot) < 0.0000001 Then Say("Punktid on samas kohas.") Else Draw(across(second.Spot), True)
        Loop
    End Function

    ''' <summary>Sirge suund nurgast klõpsatud poole (täpselt sirge järgi, mitte klõpsu järgi).</summary>
    Private Shared Function SideOf(picked As CadStep, vertex As DPoint) As DPoint
        Dim u = picked.Hit.Curve.Heading(0)
        Return If((picked.Spot - vertex).Dot(u) < 0, -1.0 * u, u)
    End Function

    ''' <summary>Nurgapoolitaja kahe sirge vahel.</summary>
    Private Iterator Function StepsBisector(aux As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim first = AskItem("Vali esimene sirge.", AddressOf IsStraight, "Siin ei ole sirget.")
            Yield first
            Dim second = AskItem("Vali teine sirge.", Function(found) IsStraight(found) AndAlso Not found.Same(first.Hit), "Siin ei ole teist sirget.")
            second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
            Yield second
            Dim crossing = DraftGeometry.SupportCrossings(first.Hit.Curve, second.Hit.Curve)
            If crossing.Count = 0 Then
                Say("Sirged on paralleelsed: nurka ei ole.")
                Continue Do
            End If
            Dim v = crossing(0)
            Dim one = SideOf(first, v), two = SideOf(second, v)
            Dim direction = one + two
            If direction.Size < 0.000001 Then direction = one.Left()
            Draw(DraftCurve.Line(v, v + Math.Max(first.Spot.DistanceTo(v), second.Spot.DistanceTo(v)) * direction.Unit()), aux)
        Loop
    End Function

    ''' <summary>Abijoonte järgi joonistamine: algab lõikepunktist, iga järgmine klõps abijoonel toob joone järgmise lõikepunktini.</summary>
    Private Iterator Function StepsTraceGuides() As IEnumerable(Of CadStep)
        Do
            Dim start = AskSpot("Klõpsa abijoonte lõikepunkti, kust kontuur algab.")
            Yield start
            Dim here = start.Spot
            Dim first = here
            Do
                Dim from = here
                Dim walk = AskItem("Klõpsa abijoonel suunas, kuhu kontuur edasi läheb.", Function(found) found.Guide AndAlso found.Curve IsNot Nothing AndAlso found.Curve.At(found.Curve.Locate(from)).DistanceTo(from) < 0.001,
                                   "Klõpsa abijoont, mis läbib viimast punkti.")
                walk.Preview = Function(p) Ghosts(TracedPart(from, p))
                Yield walk
                Dim part = TracedPart(from, walk.Spot)
                If part Is Nothing Then
                    Say("Selles suunas ei ole abijoonel enam lõikepunkti.")
                    Continue Do
                End If
                Draw(part, False)
                here = part.B
                If here.DistanceTo(first) < 0.0001 Then
                    Report(DxfSorter.UiText.Translate("Kontuur on kinni."))
                    Exit Do
                End If
            Loop
        Loop
    End Function

    ' Osa abijoonest punktist from kuni esimese lõikepunktini klõpsatud kohast edasi.
    Private Function TracedPart(from As DPoint, click As DPoint) As DraftCurve
        Dim guide = PieceNear(click, PixelsToMm(10), Function(found) found.Guide AndAlso found.Curve IsNot Nothing AndAlso found.Curve.At(found.Curve.Locate(from)).DistanceTo(from) < 0.001)
        If Not guide.Found Then Return Nothing
        Dim others = AllPieces().Where(Function(found) found.Guide AndAlso found.Curve IsNot Nothing AndAlso Not found.Same(guide)).ToList()
        Dim best As DraftCurve = Nothing
        If Not guide.Curve.IsArc Then
            Dim u = guide.Curve.Heading(0)
            Dim side = If((click - from).Dot(u) < 0, -1.0, 1.0), wanted = Math.Abs((click - from).Dot(u))
            Dim bestDistance = Double.MaxValue
            For Each other In others
                For Each spot In DraftGeometry.SupportCrossings(guide.Curve, other.Curve)
                    Dim distance = side * (spot - from).Dot(u)
                    If distance < wanted - 0.000001 OrElse distance < 0.0001 OrElse distance >= bestDistance Then Continue For
                    bestDistance = distance
                    best = DraftCurve.Line(from, spot)
                Next
            Next
            Return best
        End If
        ' Abiringil: klõpsatud suunas lühemat teed pidi.
        Dim c = guide.Curve.Center
        Dim start = (from - c).Angle
        Dim turn = DraftCurve.Wrap((click - c).Angle - start)
        Dim ccw = turn <= Math.PI
        Dim least = If(ccw, turn, DraftCurve.TwoPi - turn), closest = Double.MaxValue
        For Each other In others
            For Each spot In DraftGeometry.SupportCrossings(guide.Curve, other.Curve)
                Dim angle = DraftCurve.Wrap((spot - c).Angle - start)
                Dim travelled = If(ccw, angle, DraftCurve.Wrap(-angle))
                If travelled < least - 0.000001 OrElse travelled < 0.000001 OrElse travelled >= closest Then Continue For
                closest = travelled
                best = DraftCurve.Arc(c, guide.Curve.Radius, start, If(ccw, travelled, -travelled))
            Next
        Next
        Return best
    End Function
End Class
