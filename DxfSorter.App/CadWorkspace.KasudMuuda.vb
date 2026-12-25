Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.GeoObject
Imports DxfSorter.Drafting

' 1.37.0: muutmine, parandamine ja kustutamine. Nagu tema 2D CAD-is: kõigepealt määratakse muudatus (kaugus, nurk, tegur, telg),
' siis klõpsatakse elemente või tõmmatakse raam kahe klõpsuga – iga valik muutub kohe; nupp Kõik võtab kogu joonise ja Ctrl kogub
' mitu elementi enne rakendamist. Lisaks: kui elemendid on enne käsku juba valitud, rakendub muudatus kohe neile.
Partial Friend NotInheritable Class CadWorkspace

    Private Const PickSet As String = "Vali elemendid: klõps, raam kahe klõpsuga või nupp Kõik."
    Private Const PickMore As String = "Vali veel elemente või lõpeta (Esc)."

    ''' <summary>Rakendab muudatuse valitud elementidele, kuni käsk lõpetatakse.</summary>
    Private Iterator Function ApplyToSets(accept As Func(Of Piece, Boolean), work As Action(Of List(Of Piece)), Optional copies As Boolean = False) As IEnumerable(Of CadStep)
        Dim known = startSelection.Where(accept).ToList()
        startSelection = New List(Of Piece)
        Dim again = False
        If known.Count > 0 Then
            reworked = known.Count
            work(known)
            ReportChanged(reworked)
            again = True
        End If
        Do
            Dim pick = AskSet(If(again, PickMore, PickSet), accept)
            pick.ShowCopies = copies
            Yield pick
            reworked = pick.Hits.Count
            work(pick.Hits.ToList())
            ReportChanged(reworked)
            again = True
        Loop
    End Function

    ' Mitu valitud elementi päriselt muutus (käsk vähendab, kui mõni jäi muutmata).
    Private reworked As Integer

    Private Sub ReportChanged(count As Integer)
        Report(DxfSorter.UiText.Translate("Muudetud elemente:") & " " & count.ToString(Globalization.CultureInfo.CurrentCulture))
    End Sub

    Private Function CopyCount() As Integer
        Return CInt(copiesBox.Value)
    End Function

    ' ---------- nihuta ----------

    Private Enum Heading
        Across
        Up
        Free
    End Enum

    ''' <summary>Nihutamine või kopeerimine (Copy): kaugus või kaks punkti; mitu koopiat – iga järgmine sama nihke võrra edasi.</summary>
    Private Iterator Function StepsMove(direction As Heading, copy As Boolean) As IEnumerable(Of CadStep)
        Dim along = If(direction = Heading.Across, New DPoint(1, 0), New DPoint(0, 1))
        Dim by As DPoint
        Do
            Dim first = If(direction = Heading.Free, AskSpot("Klõpsa lähtepunkti."),
                           AskSpotOrValue(If(direction = Heading.Across, "Sisesta nihe X-suunas või klõpsa lähtepunkti.", "Sisesta nihe Y-suunas või klõpsa lähtepunkti.")))
            first.ShowCopies = copy
            Yield first
            If first.Gave = StepAnswer.Value Then
                by = first.Number * along
            Else
                Dim a = first.Spot
                Dim ending = Function(p As DPoint) If(direction = Heading.Free, p, a + (p - a).Dot(along) * along)
                Dim second = AskSpot("Klõpsa sihtpunkti.", a, Function(p) Ghosts(DraftCurve.Line(a, ending(p))))
                second.ShowCopies = copy
                Yield second
                by = ending(second.Spot) - a
            End If
            If by.Size > 0.0000001 Then Exit Do
            Say("Nihe peab olema nullist erinev.")
        Loop
        Dim shift = by
        For Each ask In ApplyToSets(AddressOf Everything, Sub(picked) Transform(picked, Enumerable.Range(1, If(copy, CopyCount(), 1)).Select(Function(index) DraftMove.Shift(index * shift)), copy), copy)
            Yield ask
        Next
    End Function

    Private Function Everything(found As Piece) As Boolean
        Return Not found.Guide
    End Function

    ' ---------- pööra, skaleeri, peegelda ----------

    ''' <summary>Pööramine ümber punkti; twoPoints: pööre ja nihe lähtepunktist sihtpunkti korraga.</summary>
    Private Iterator Function StepsRotate(twoPoints As Boolean, copy As Boolean) As IEnumerable(Of CadStep)
        Dim center = AskSpot(If(twoPoints, "Klõpsa lähtepunkti.", "Klõpsa pöördekeset."))
        center.ShowCopies = copy
        Yield center
        Dim c = center.Spot, shift = New DPoint(0, 0)
        If twoPoints Then
            Dim target = AskSpot("Klõpsa sihtpunkti.", c, Function(p) Ghosts(DraftCurve.Line(c, p)))
            Yield target
            shift = target.Spot - c
        End If
        Dim angle = 0.0
        Do
            Dim turn = AskSpotOrValue("Sisesta pöördenurk (kraadides, vastupäeva) või klõpsa suunda.", c + shift, Function(p) Ghosts(DraftCurve.Line(c + shift, p)), AtAngle(c + shift))
            turn.ShowCopies = copy
            Yield turn
            angle = If(turn.Gave = StepAnswer.Value, turn.Number * Math.PI / 180, (turn.Spot - c - shift).Angle)
            If Math.Abs(angle) > 0.000000001 Then Exit Do
            Say("Nurk peab olema nullist erinev.")
        Loop
        Dim moves = Function() Enumerable.Range(1, If(copy, CopyCount(), 1)).Select(Function(index) DraftMove.Turn(c, index * angle).Followed(DraftMove.Shift(index * shift)))
        For Each ask In ApplyToSets(AddressOf Everything, Sub(picked) Transform(picked, moves(), copy), copy)
            Yield ask
        Next
    End Function

    Private Iterator Function StepsScale(twoPoints As Boolean, copy As Boolean) As IEnumerable(Of CadStep)
        Dim center = AskSpot(If(twoPoints, "Klõpsa lähtepunkti.", "Klõpsa keskpunkti."))
        center.ShowCopies = copy
        Yield center
        Dim c = center.Spot, shift = New DPoint(0, 0)
        If twoPoints Then
            Dim target = AskSpot("Klõpsa sihtpunkti.", c, Function(p) Ghosts(DraftCurve.Line(c, p)))
            Yield target
            shift = target.Spot - c
        End If
        Dim factor = 1.0
        Do
            Dim size = AskValue("Sisesta tegur (2 = kaks korda suurem, 0.5 = poole väiksem).")
            size.ShowCopies = copy
            Yield size
            factor = size.Number
            If factor > 0 Then Exit Do
            Say("Tegur peab olema suurem kui 0.")
        Loop
        Dim moves = Function() Enumerable.Range(1, If(copy, CopyCount(), 1)).Select(Function(index) DraftMove.Resize(c, Math.Pow(factor, index)).Followed(DraftMove.Shift(index * shift)))
        For Each ask In ApplyToSets(AddressOf Everything, Sub(picked) Transform(picked, moves(), copy), copy)
            Yield ask
        Next
    End Function

    ''' <summary>Peegeldamine: horisontaalse või vertikaalse telje, kahe punktiga antud telje või punkti suhtes.</summary>
    Private Iterator Function StepsMirror(kind As String, copy As Boolean) As IEnumerable(Of CadStep)
        Dim move As DraftMove
        Select Case kind
            Case "keskpunkt"
                Dim center = AskSpot("Klõpsa sümmeetriapunkti.")
                Yield center
                move = DraftMove.Turn(center.Spot, Math.PI)
            Case "kaks"
                Dim first = AskSpot("Klõpsa peegeltelje esimest punkti.")
                Yield first
                Dim a = first.Spot
                Do
                    Dim second = AskSpot("Klõpsa peegeltelje teist punkti.", a, Function(p) Ghosts(DraftCurve.Line(a, p)))
                    Yield second
                    If a.DistanceTo(second.Spot) > 0.0000001 Then
                        move = DraftMove.Mirror(a, second.Spot - a)
                        Exit Do
                    End If
                    Say("Punktid on samas kohas.")
                Loop
            Case Else
                Dim along = If(kind = "horisontaal", New DPoint(1, 0), New DPoint(0, 1))
                Dim line = AskSpot(If(kind = "horisontaal", "Klõpsa punkti horisontaalsel peegelteljel.", "Klõpsa punkti vertikaalsel peegelteljel."), Nothing,
                                   Function(p) Ghosts(DraftCurve.Line(p - AuxReach * along, p + AuxReach * along)))
                Yield line
                move = DraftMove.Mirror(line.Spot, along)
        End Select
        Dim chosen = move
        For Each ask In ApplyToSets(AddressOf Everything, Sub(picked) Transform(picked, {chosen}, copy))
            Yield ask
        Next
    End Function

    ' ---------- venita ----------

    Private Iterator Function StepsStretch(direction As Heading) As IEnumerable(Of CadStep)
        Dim along = If(direction = Heading.Across, New DPoint(1, 0), New DPoint(0, 1))
        Dim by As DPoint
        Do
            Dim first = If(direction = Heading.Free, AskSpot("Klõpsa lähtepunkti."),
                           AskSpotOrValue(If(direction = Heading.Across, "Sisesta venitus X-suunas või klõpsa lähtepunkti.", "Sisesta venitus Y-suunas või klõpsa lähtepunkti.")))
            Yield first
            If first.Gave = StepAnswer.Value Then
                by = first.Number * along
            Else
                Dim a = first.Spot
                Dim ending = Function(p As DPoint) If(direction = Heading.Free, p, a + (p - a).Dot(along) * along)
                Dim second = AskSpot("Klõpsa sihtpunkti.", a, Function(p) Ghosts(DraftCurve.Line(a, ending(p))))
                Yield second
                by = ending(second.Spot) - a
            End If
            If by.Size > 0.0000001 Then Exit Do
            Say("Venitus peab olema nullist erinev.")
        Loop
        Do
            Dim box As New CadStep With {.Prompt = "Tõmba raam ümber punktide, mis nihkuvad: klõpsa raami esimest nurka.", .WantsSet = True, .PointFrame = True}
            Yield box
            Dim changes As New List(Of Reshaped)
            For Each found In DrawnPieces()
                Dim made = DraftGeometry.Stretch(found.Curve, AddressOf box.InFrame, by)
                If made IsNot found.Curve Then changes.Add(New Reshaped(found, made))
            Next
            Dim others = AllPieces().Where(Function(found) found.Curve Is Nothing AndAlso Not found.Guide AndAlso
                box.InFrame(New DPoint(found.Item.GetBoundingBox().Xmin, found.Item.GetBoundingBox().Ymin)) AndAlso box.InFrame(New DPoint(found.Item.GetBoundingBox().Xmax, found.Item.GetBoundingBox().Ymax))).ToList()
            If changes.Count + others.Count = 0 Then
                Say("Raami sisse ei jäänud ühtegi punkti.")
                Continue Do
            End If
            AsOneStep(Sub()
                          Rework(changes)
                          If others.Count > 0 Then Transform(others, {DraftMove.Shift(by)}, False)
                      End Sub)
            ReportChanged(changes.Count + others.Count)
        Loop
    End Function

    ' ---------- lühenda, pikenda, poolita, ühenda ----------

    ''' <summary>Lühendab või pikendab ühte elementi teise juurde.</summary>
    Private Iterator Function StepsTrimOne() As IEnumerable(Of CadStep)
        Do
            Dim first = AskItem("Klõpsa elementi, mida muuta (alles jääb klõpsatud pool).", AddressOf IsDrawnCurve)
            Yield first
            Dim second = AskItem("Klõpsa elementi, milleni lühendada või pikendada (sobib ka abijoon).", Function(found) IsCurve(found) AndAlso Not found.Same(first.Hit))
            second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
            second.Preview = Function(p)
                                 Dim other = PieceNear(p, PixelsToMm(10), second.Accept)
                                 Return Ghosts(If(other.Found, DraftGeometry.TrimTo(first.Hit.Curve, first.Spot, other.Curve), Nothing))
                             End Function
            Yield second
            Dim result = DraftGeometry.TrimTo(first.Hit.Curve, first.Spot, second.Hit.Curve)
            If result Is Nothing Then Say("Elemendid ei lõiku.") Else Rework({New Reshaped(first.Hit, result)})
        Loop
    End Function

    ''' <summary>Lühendab või pikendab mõlemad elemendid nende lõikepunktini.</summary>
    Private Iterator Function StepsTrimBoth() As IEnumerable(Of CadStep)
        Do
            Dim first = AskItem("Klõpsa esimest elementi (alles jääb klõpsatud pool).", AddressOf IsDrawnCurve)
            Yield first
            Dim second = AskItem("Klõpsa teist elementi (alles jääb klõpsatud pool).", Function(found) IsDrawnCurve(found) AndAlso Not found.Same(first.Hit))
            second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
            Yield second
            Dim place = DraftGeometry.Closest(DraftGeometry.SupportCrossings(first.Hit.Curve, second.Hit.Curve), first.Spot)
            If Not place.HasValue Then
                Say("Elemendid ei lõiku.")
            Else
                Rework({New Reshaped(first.Hit, DraftGeometry.TrimAt(first.Hit.Curve, first.Spot, place.Value)), New Reshaped(second.Hit, DraftGeometry.TrimAt(second.Hit.Curve, second.Spot, place.Value))})
            End If
        Loop
    End Function

    Private Iterator Function StepsSplit() As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Vali element, mida poolitada.", AddressOf IsDrawnCurve)
            Yield pick
            Dim place = AskSpot("Klõpsa kohta, kust element poolitada.")
            place.Chosen = New List(Of DraftCurve) From {pick.Hit.Curve}
            Yield place
            Dim spot = pick.Hit.Curve.At(pick.Hit.Curve.Locate(place.Spot))
            Dim parts = DraftGeometry.SplitAt(pick.Hit.Curve, spot)
            If parts.Count = 1 AndAlso Not pick.Hit.Curve.IsCircle Then
                Say("See koht on elemendi otsas: poolitada ei ole midagi.")
            Else
                Rework({New Reshaped(pick.Hit, parts.ToArray())})
                Report(DxfSorter.UiText.Translate(If(parts.Count = 1, "Ring on selles kohas lahti: teine poolitus teeb sellest kaks kaart.", "Element on kaheks poolitatud.")))
            End If
        Loop
    End Function

    ''' <summary>Poolitab kaks ristuvat elementi nende lõikepunktides.</summary>
    Private Iterator Function StepsSplitCrossing() As IEnumerable(Of CadStep)
        Do
            Dim first = AskItem("Vali esimene kahest ristuvast elemendist.", AddressOf IsDrawnCurve)
            Yield first
            Dim second = AskItem("Vali teine ristuv element.", Function(found) IsDrawnCurve(found) AndAlso Not found.Same(first.Hit))
            second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
            Yield second
            Dim places = DraftGeometry.Crossings(first.Hit.Curve, second.Hit.Curve)
            If places.Count = 0 Then
                Say("Elemendid ei ristu.")
                Continue Do
            End If
            Dim cut = Function(source As DraftCurve)
                          Dim parts As New List(Of DraftCurve) From {source}
                          For Each spot In places
                              Dim at = spot
                              parts = parts.SelectMany(Function(part) If(part.Covers(at, 0.0001), DraftGeometry.SplitAt(part, at), New List(Of DraftCurve) From {part})).ToList()
                          Next
                          Return parts.ToArray()
                      End Function
            Rework({New Reshaped(first.Hit, cut(first.Hit.Curve)), New Reshaped(second.Hit, cut(second.Hit.Curve))})
            Report(DxfSorter.UiText.Translate("Elemendid on lõikepunktis poolitatud."))
        Loop
    End Function

    Private Iterator Function StepsCombine() As IEnumerable(Of CadStep)
        Do
            Dim first = AskItem("Vali esimene element, mida ühendada.", AddressOf IsDrawnCurve)
            Yield first
            Dim second = AskItem("Vali teine element.", Function(found) IsDrawnCurve(found) AndAlso Not found.Same(first.Hit))
            second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
            Yield second
            Dim result = DraftGeometry.Combine(first.Hit.Curve, second.Hit.Curve)
            If result Is Nothing Then
                Say("Ühendada saab samal sirgel või samal ringil olevaid elemente, mille otsad kokku puutuvad.")
            Else
                Rework({New Reshaped(first.Hit, result), New Reshaped(second.Hit)})
            End If
        Loop
    End Function

    ''' <summary>Sulgeb lahtise kontuuri: otsad pikendatakse kokku, kui need lõikuvad lähedal, muidu tuleb vahele sirge.</summary>
    Private Iterator Function StepsClose() As IEnumerable(Of CadStep)
        Do
            Dim pick As New CadStep With {.Prompt = "Klõpsa lahtist kontuuri.", .WantsItem = True, .WholeContour = True, .Accept = AddressOf IsDrawnCurve, .Refusal = "Siin ei ole kontuuri."}
            Yield pick
            Dim members = ContourOf(pick.Hit).Select(Function(found) found.Curve).ToList()
            Dim open = DraftContours.Joints(members).Where(Function(joint) joint.Count = 1).ToList()
            If open.Count = 0 Then
                Say("See kontuur on juba kinni.")
            ElseIf open.Count <> 2 Then
                Say("Kontuuril on rohkem kui kaks lahtist otsa: sulge see käsitsi.")
            Else
                Draw(DraftCurve.Line(open(0).Place, open(1).Place), False)
                Report(DxfSorter.UiText.Translate("Kontuur on kinni."))
            End If
        Loop
    End Function

    ' ---------- raadius ja läbimõõt ----------

    ''' <summary>Muudab ümarduste raadiust: naabrid lähevad uue kaarega sujuvalt kokku.</summary>
    Private Iterator Function StepsChangeRadius() As IEnumerable(Of CadStep)
        Dim wanted = 0.0
        Do
            Dim ask = AskValue("Sisesta uus ümarduse raadius.")
            Yield ask
            wanted = ask.Number
            If wanted > 0 Then Exit Do
            Say("Mõõt peab olema suurem kui 0.")
        Loop
        Dim only = AskValue("Sisesta praegune raadius, kui muuta ainult selliseid (Enter = kõik valitud ümardused).", True)
        Yield only
        Dim filter = If(only.Gave = StepAnswer.Value, only.Number, 0.0)
        For Each ask In ApplyToSets(Function(found) IsDrawnCurve(found) AndAlso found.Curve.IsArc AndAlso Not found.Curve.IsCircle AndAlso (filter <= 0 OrElse Math.Abs(found.Curve.Radius - filter) < 0.005),
                                    Sub(picked) ReFillet(picked, wanted))
            Yield ask
        Next
    End Function

    Private Sub ReFillet(picked As List(Of Piece), radius As Double)
        Dim failed = 0
        Dim tips As New TipIndex(DrawnPieces())
        ' Üks sirge võib olla kahe ümarduse vahel: teine ümardus alustab juba muudetud kujust.
        Dim shapes As New Dictionary(Of (IGeoObject, Integer), Reshaped)
        Dim present = Function(found As Piece) As DraftCurve
                          Dim known As Reshaped = Nothing
                          Return If(shapes.TryGetValue((found.Item, found.Index), known), known.Result(0), found.Curve)
                      End Function
        For Each target In picked
            Dim arc = target.Curve
            Dim one = tips.At(arc.A, target.Kind, target), two = tips.At(arc.B, target.Kind, target)
            Dim result As CornerResult = Nothing
            If one.Found AndAlso two.Found AndAlso Not one.Same(two) Then
                Dim first = present(one), second = present(two)
                result = DraftCorners.Fillet(first, first.At(0.5), second, second.At(0.5), radius)
            End If
            If result Is Nothing OrElse result.Problem <> "" Then
                failed += 1
                Continue For
            End If
            shapes((one.Item, one.Index)) = New Reshaped(one, result.First)
            shapes((two.Item, two.Index)) = New Reshaped(two, result.Second)
            Dim changed = New Reshaped(target, result.Added(0))
            changed.Work = If(CornerWorkOf(target.Item), New CornerWork())
            shapes((target.Item, target.Index)) = changed
        Next
        If shapes.Count > 0 Then Rework(shapes.Values)
        reworked = picked.Count - failed
        If failed > 0 Then Say("Osa kaari jäi muutmata: kaare mõlemas otsas peab olema element ja raadius peab sinna mahtuma.")
    End Sub

    Private Iterator Function StepsChangeDiameter() As IEnumerable(Of CadStep)
        Dim wanted = 0.0
        Do
            Dim ask = AskValue("Sisesta uus ringi läbimõõt.")
            Yield ask
            wanted = ask.Number
            If wanted > 0 Then Exit Do
            Say("Mõõt peab olema suurem kui 0.")
        Loop
        Dim only = AskValue("Sisesta praegune läbimõõt, kui muuta ainult selliseid (Enter = kõik valitud ringid).", True)
        Yield only
        Dim filter = If(only.Gave = StepAnswer.Value, only.Number, 0.0)
        For Each ask In ApplyToSets(Function(found) IsDrawnCurve(found) AndAlso found.Curve.IsCircle AndAlso (filter <= 0 OrElse Math.Abs(2 * found.Curve.Radius - filter) < 0.005),
                                    Sub(picked) Rework(picked.Select(Function(found) New Reshaped(found, DraftCurve.Circle(found.Curve.Center, wanted / 2)))))
            Yield ask
        Next
    End Function

    ''' <summary>Valitud elemendid omaette objektidena: kui murdjoonest on valitud ainult mõni külg, lahutatakse see murdjoon elementideks.</summary>
    Private Function WholeItems(picked As List(Of Piece)) As List(Of IGeoObject)
        Dim result As New List(Of IGeoObject)
        For Each group In picked.GroupBy(Function(found) found.Item).ToList()
            Dim parts = PiecesOf(group.Key)
            If parts.Count = group.Count() Then
                result.Add(group.Key)
                Continue For
            End If
            DrawingModel.Remove(group.Key)
            For Each part In parts
                Dim made = Like_(group.Key, part.Curve)
                DrawingModel.Add(made)
                If group.Any(Function(found) found.Index = part.Index) Then result.Add(made)
            Next
        Next
        Return result
    End Function

    ''' <summary>Klõpsatud elementidele ülal valitud värv või joonetüüp.</summary>
    Private Iterator Function StepsRestyle(colour As Boolean) As IEnumerable(Of CadStep)
        For Each ask In ApplyToSets(AddressOf Everything, Sub(picked) AsOneStep(Sub()
                                                                                    Dim project = cad.CadFrame.Project
                                                                                    For Each item In WholeItems(picked)
                                                                                        If colour Then
                                                                                            Dim target = TryCast(item, CADability.Attribute.IColorDef)
                                                                                            If target IsNot Nothing Then target.ColorDef = If(chosenColour, project.ColorList.Current)
                                                                                        Else
                                                                                            Dim target = TryCast(item, CADability.Attribute.ILinePattern)
                                                                                            If target IsNot Nothing Then target.LinePattern = If(chosenPattern, project.LinePatternList.Current)
                                                                                        End If
                                                                                    Next
                                                                                End Sub))
            Yield ask
        Next
    End Function

    ''' <summary>Joonise nullpunkt klõpsatud kohta: kogu joonis (ka abijooned) nihkub, teljed jäävad nullpunkti.</summary>
    Private Iterator Function StepsZero() As IEnumerable(Of CadStep)
        Dim ask = AskSpot("Klõpsa kohta, kuhu nullpunkt läheb (kogu joonis nihkub).")
        Yield ask
        Dim shift = New DPoint(0, 0) - ask.Spot
        If shift.Size < 0.0000001 Then Return
        AsOneStep(Sub()
                      For Each item In AllPieces().Select(Function(found) found.Item).Distinct().Where(Function(one) Not IsAxisGuide(one)).ToList()
                          item.Modify(AsModOp(DraftMove.Shift(shift)))
                      Next
                  End Sub)
        SendCommand("MenuId.Zoom.Total")
    End Function

    ' ---------- kustuta ----------

    Private Iterator Function StepsErase(contours As Boolean) As IEnumerable(Of CadStep)
        Dim known = startSelection.Where(AddressOf Everything).ToList()
        startSelection = New List(Of Piece)
        If known.Count > 0 AndAlso Not contours Then
            ReportErased(known.Count, Erase_(known, True))
        End If
        Do
            Dim pick = AskSet(If(contours, "Klõpsa kontuuri, mida kustutada.", "Klõpsa elementi, mida kustutada, või tõmba raam kahe klõpsuga."), AddressOf Everything)
            pick.WholeContour = contours
            Yield pick
            ReportErased(pick.Hits.Count, Erase_(pick.Hits.ToList(), Not contours))
        Loop
    End Function

    ' Ctrl+A valib joonise, mitte teljed ja abijooned (abijooni kustutab oma käsk).
    Private Sub LeaveGuidesOut()
        Dim kept As New GeoObjectList()
        For Each item In SelectedObjects()
            If Not IsAuxObject(item) Then kept.Add(item)
        Next
        cad.CadFrame.SelectedObjects = kept
    End Sub

    Private Iterator Function StepsEraseGuides() As IEnumerable(Of CadStep)
        Do
            Dim pick = AskSet("Klõpsa abijoont, mida kustutada, või vajuta Kõik.", Function(found) found.Guide AndAlso Not IsAxisGuide(found.Item))
            Yield pick
            ReportErased(pick.Hits.Count, Erase_(pick.Hits.ToList(), False))
        Loop
    End Function

    ''' <summary>Leiab väikesed kontuurid (pindala) või lühikesed elemendid (pikkus), näitab need ette ja kustutab alles pärast kinnitust.</summary>
    Private Iterator Function StepsEraseSmall(contours As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim ask = AskValue(If(contours, "Sisesta suurim pindala mm²: sellised ja väiksemad kinnised kontuurid leitakse üles.", "Sisesta suurim pikkus: sellised ja lühemad elemendid leitakse üles."))
            Yield ask
            Dim limit = ask.Number
            Dim drawn = DrawnPieces()
            Dim targets As New List(Of Piece)
            Dim groups = 0
            If contours Then
                Dim curves = drawn.Select(Function(found) found.Curve).ToList()
                For Each group In DraftContours.Groups(curves)
                    Dim ordered = DraftContours.Ordered(group.Select(Function(index) curves(index)).ToList())
                    If ordered Is Nothing OrElse Math.Abs(DraftContours.SignedArea(ordered)) > limit + 0.000001 Then Continue For
                    targets.AddRange(group.Select(Function(index) drawn(index)))
                    groups += 1
                Next
            Else
                targets = drawn.Where(Function(found) found.Curve.Length <= limit + 0.000001).ToList()
                groups = targets.Count
            End If
            If targets.Count = 0 Then
                Say(If(contours, "Nii väikeseid kontuure ei ole.", "Nii lühikesi elemente ei ole."))
                Continue Do
            End If
            Report(DxfSorter.UiText.Translate(If(contours, "Leitud kontuure:", "Leitud elemente:")) & " " & groups.ToString(Globalization.CultureInfo.CurrentCulture))
            Dim confirm As New CadStep With {.Prompt = "Leitud osad on joonisel sinised. Enter või OK kustutab, uus arv otsib uuesti, Esc loobub.", .WantsBlank = True, .WantsValue = True, .Chosen = targets.Select(Function(found) found.Curve).ToList()}
            Yield confirm
            If confirm.Gave = StepAnswer.Blank Then
                ReportErased(targets.Count, Erase_(targets, False))
            End If
        Loop
    End Function

    ''' <summary>Kustutamine omaduste järgi: värv, joonetüüp ja liik koos (näiteks kõik punased kriipsjoonega ringid).</summary>
    Private Sub EraseByProperty()
        If Not EnsureStarted() Then Return
        StopCommand()
        Dim pieces = AllPieces().Where(Function(one) Not IsAxisGuide(one.Item)).ToList()
        If pieces.Count = 0 Then
            statusLabel.Text = DxfSorter.UiText.Translate("Joonis on tühi.")
            Return
        End If
        Dim colourOf = Function(found As Piece)
                           Dim tinted = TryCast(found.Item, CADability.Attribute.IColorDef)?.ColorDef
                           If tinted Is Nothing Then Return "–"
                           Return tinted.Color.R.ToString() & ", " & tinted.Color.G.ToString() & ", " & tinted.Color.B.ToString()
                       End Function
        Dim patternOf = Function(found As Piece)
                            Dim pattern = TryCast(found.Item, CADability.Attribute.ILinePattern)?.LinePattern
                            Return If(pattern Is Nothing, "–", LineTypeName(pattern))
                        End Function
        Dim kindOf = Function(found As Piece) As String
                         If found.Guide Then Return DxfSorter.UiText.Translate("Abijooned")
                         If found.Curve IsNot Nothing Then Return DxfSorter.UiText.Translate(If(Not found.Curve.IsArc, "Jooned", If(found.Curve.IsCircle, "Ringid", "Kaared")))
                         If TypeOf found.Item Is CADability.GeoObject.Text Then Return DxfSorter.UiText.Translate("Tekstid")
                         If TypeOf found.Item Is Dimension Then Return DxfSorter.UiText.Translate("Mõõdud")
                         If TypeOf found.Item Is CADability.GeoObject.Point Then Return DxfSorter.UiText.Translate("Punktid")
                         Return DxfSorter.UiText.Translate("Muud objektid")
                     End Function
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim px = Function(value As Integer) CInt(value * ratio)
        Using window As New Form With {.Text = DxfSorter.UiText.Translate("Kustuta omaduste järgi"), .FormBorderStyle = FormBorderStyle.FixedDialog, .MaximizeBox = False, .MinimizeBox = False,
            .StartPosition = FormStartPosition.CenterParent, .ClientSize = New Size(px(620), px(360)), .Font = New Font("Segoe UI", 9.0F), .ShowInTaskbar = False, .AutoScaleMode = AutoScaleMode.None}
            Dim lists As New List(Of CheckedListBox)
            Dim keys = {colourOf, patternOf, kindOf}
            Dim captions = {"Värv (R, G, B)", "Joonetüüp", "Liik"}
            Dim found = New Label With {.Location = New System.Drawing.Point(px(12), px(314)), .Size = New Size(px(330), px(34)), .TextAlign = ContentAlignment.MiddleLeft}
            Dim matching = Function() pieces.Where(Function(one) Enumerable.Range(0, 3).All(Function(index) lists(index).CheckedItems.Contains(keys(index)(one)))).ToList()
            For index = 0 To 2
                Dim left = px(12 + index * 202)
                window.Controls.Add(New Label With {.Text = DxfSorter.UiText.Translate(captions(index)), .Location = New System.Drawing.Point(left, px(10)), .Size = New Size(px(190), px(20))})
                Dim box As New CheckedListBox With {.Location = New System.Drawing.Point(left, px(32)), .Size = New Size(px(190), px(272)), .CheckOnClick = True, .IntegralHeight = False}
                Dim key = keys(index)
                For Each entry In pieces.Select(Function(one) key(one)).Distinct().OrderBy(Function(one) one)
                    ' Värv ja joonetüüp on alguses kõik sees; mis liiki kustutada, valib kasutaja.
                    box.Items.Add(entry, index < 2)
                Next
                AddHandler box.ItemCheck, Sub() window.BeginInvoke(New System.Action(Sub() found.Text = DxfSorter.UiText.Translate("Kustub elemente:") & " " & matching().Count.ToString(Globalization.CultureInfo.CurrentCulture)))
                window.Controls.Add(box)
                lists.Add(box)
            Next
            Dim yes As New Button With {.Text = DxfSorter.UiText.Translate("Kustuta"), .DialogResult = DialogResult.OK, .Location = New System.Drawing.Point(px(410), px(316)), .Size = New Size(px(94), px(30))}
            Dim no As New Button With {.Text = DxfSorter.UiText.Translate("Loobu"), .DialogResult = DialogResult.Cancel, .Location = New System.Drawing.Point(px(512), px(316)), .Size = New Size(px(94), px(30))}
            window.Controls.AddRange(New Control() {found, yes, no})
            window.AcceptButton = yes
            window.CancelButton = no
            AppTheme.Apply(window)
            If window.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            Dim targets = matching()
            If targets.Count = 0 Then
                statusLabel.Text = DxfSorter.UiText.Translate("Midagi ei kustutatud: märgi värv, joonetüüp ja liik.")
                Return
            End If
            Erase_(targets, False)
            statusLabel.Text = DxfSorter.UiText.Translate("Kustutatud elemente:") & " " & targets.Count.ToString(Globalization.CultureInfo.CurrentCulture)
        End Using
    End Sub
End Class
