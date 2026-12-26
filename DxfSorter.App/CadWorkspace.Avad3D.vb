Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Bending
Imports DxfSorter.Drafting

' 1.40.0: lehtdetaili avad, nurgad ja äärepaine. Koht loetakse nagu joonisel ja pingil: seina välisnurgast (painde poolel seina
' välispinnast), mitte painde algusest. Ava saab hiljem valida (klõps servale), lohistada, paneelilt täpselt paika panna ja korrata.
Partial Friend NotInheritable Class CadWorkspace

    ' ---------- koht seinal ----------

    Private roomFor As SheetBody
    Private roomWall As FoldedSheet.Wall
    Private roomNow As SheetPart.WallRoom

    ''' <summary>Seina teljed ja välismõõdud (viimane jääb meelde: hiireliigutus küsib sama seina korduvalt).</summary>
    Private Function RoomOf(hit As SceneHit) As SheetPart.WallRoom
        Dim place = hit.Flat
        Dim wall = hit.Sheet.Shown.Walls(hit.Piece.Patch.WallIndex)
        If hit.Sheet.Spread Is Nothing AndAlso roomFor Is hit.Sheet AndAlso roomWall Is wall Then Return roomNow
        Dim found = hit.Sheet.Part.RoomAt(hit.Sheet.Folded, place)
        If found Is Nothing Then Return New SheetPart.WallRoom With {.Corner = New DPoint(0, 0), .U = New DPoint(1, 0), .N = New DPoint(0, 1)}
        roomFor = hit.Sheet
        roomWall = wall
        roomNow = found
        Return found
    End Function

    ''' <summary>Hiire koht seinal: ümardatud kaugus seina nurgast; seina keskjoone lähedal täpselt keskel.</summary>
    Private Function WallSpot(hit As SceneHit) As DPoint
        Dim room = RoomOf(hit)
        Dim d = hit.Flat - room.Corner
        Dim x = d.Dot(room.U), y = d.Dot(room.N), near = PixelsToMm(7)
        x = If(Math.Abs(x - room.Wide / 2) < near, room.Wide / 2, Rounded(x))
        y = If(Math.Abs(y - room.Deep / 2) < near, room.Deep / 2, Rounded(y))
        Return room.Corner + x * room.U + y * room.N
    End Function

    ''' <summary>Trükitud X,Y seina nurgast.</summary>
    Friend Function WallPlace(hit As SceneHit, given As DPoint) As DPoint
        ' Torul on koht juba toru enda mõõtudes: X algusest, Y nihe või suund.
        If Not IsWallFace(hit) Then Return given
        Dim room = RoomOf(hit)
        Return room.Corner + given.X * room.U + given.Y * room.N
    End Function

    Private Function WallReading(action As StepAction) As IList(Of String)
        If Not IsWallFace(action.Under) Then Return Nothing
        Dim room = RoomOf(action.Under)
        Dim d = action.Pointer - room.Corner
        Dim x = d.Dot(room.U), y = d.Dot(room.N)
        Return {"X " & Mm(x) & " / " & Mm(room.Wide - x), "Y " & Mm(y) & " / " & Mm(room.Deep - y)}
    End Function

    ' Seina tasapind hiire all: iga seina ülemine ja alumine pind, lähim ees. Annab koha ka ava kohal.
    Private Iterator Function WallPlanes(at As System.Drawing.Point) As IEnumerable(Of (Hit As SceneHit, Wall As Integer))
        Dim projection = cad.CadFrame.ActiveView.Projection
        Dim ray = projection.PointBeam(at)
        Dim along = ray.Direction.Normalized
        If along * projection.Direction < 0 Then along = -along
        Dim from = ray.Location - 100000.0 * along
        For Each one In Sheets()
            Dim shown = one.Body.Shown
            For index = 0 To shown.Walls.Count - 1
                Dim wall = shown.Walls(index), normal = Gv3(wall.Normal), facing = normal * along
                If Math.Abs(facing) < 0.001 Then Continue For
                Dim top = facing < 0, number = index
                Dim depth = ((Gp3(wall.Origin) + If(top, shown.Thickness, 0.0) * normal) - from) * normal / facing
                Dim face = SceneOf(one.Item).Pieces.FirstOrDefault(Function(piece) piece.Patch IsNot Nothing AndAlso Not piece.Patch.Rim AndAlso piece.Patch.WallIndex = number AndAlso piece.Patch.Top = top)
                If face Is Nothing Then Continue For
                Yield (New SceneHit With {.Found = True, .Item = one.Item, .Piece = face, .Sheet = one.Body, .Depth = depth, .Place = from + depth * along}, index)
            Next
        Next
    End Function

    Private Shared Function LoopCurves(sheet As SheetBody, wall As Integer, index As Integer) As List(Of DraftCurve)
        Return sheet.Shown.Walls(wall).Loops(index).Select(AddressOf SheetPart.CurveOf).ToList()
    End Function

    ''' <summary>Sein hiire all, avad ei sega.</summary>
    Private Function HitWall(at As System.Drawing.Point) As SceneHit
        Dim best As SceneHit = Nothing
        For Each one In WallPlanes(at)
            If best.Found AndAlso one.Hit.Depth >= best.Depth Then Continue For
            If DraftContours.Contains(LoopCurves(one.Hit.Sheet, one.Wall, 0), one.Hit.Flat) Then best = one.Hit
        Next
        Return best
    End Function

    ''' <summary>Ava, mille serva lähedal (inside: ka mille sees) hiir on; ees olev sein varjab. Piece on ava külg, Place koht seina pinnal.</summary>
    Private Function HoleUnder(at As System.Drawing.Point, inside As Boolean) As SceneHit
        Dim best As SceneHit = Nothing, bestGap = 0.0
        If cad Is Nothing OrElse Sheets().Count = 0 Then Return best
        Dim reach = PixelsToMm(7 * Math.Max(1.0, DeviceDpi / 96.0))
        Dim front = HitScene(at)
        For Each one In WallPlanes(at)
            Dim wall = one.Wall, place = one.Hit.Flat
            If front.Found AndAlso front.Depth < one.Hit.Depth - reach - 2 * one.Hit.Sheet.Shown.Thickness Then Continue For
            For index = 1 To one.Hit.Sheet.Shown.Walls(wall).Loops.Count - 1
                Dim number = index
                Dim curves = LoopCurves(one.Hit.Sheet, wall, index)
                Dim gap = curves.Min(Function(curve) curve.Distance(place))
                If gap > reach Then
                    If Not inside Then Continue For
                    Dim within = curves.All(Function(curve) curve.IsArc) AndAlso curves(0).Center.DistanceTo(place) < curves(0).Radius OrElse DraftContours.Contains(curves, place)
                    If Not within Then Continue For
                End If
                If best.Found AndAlso (one.Hit.Depth > best.Depth + 0.01 OrElse gap >= bestGap) Then Continue For
                Dim rim = SceneOf(one.Hit.Item).Pieces.FirstOrDefault(Function(piece) piece.Patch IsNot Nothing AndAlso piece.Patch.Rim AndAlso piece.Patch.WallIndex = wall AndAlso piece.Patch.LoopIndex = number)
                If rim Is Nothing Then Continue For
                best = one.Hit
                best.Piece = rim
                bestGap = gap
                ' Koht ava serval: selle järgi leitakse ava lahtilaotuses.
                Dim on_ = curves.OrderBy(Function(curve) curve.Distance(place)).First().Nearest(place)
                Dim spot = one.Hit.Sheet.Shown.Walls(wall).Place(on_.X, on_.Y, If(one.Hit.Piece.Patch.Top, one.Hit.Sheet.Shown.Thickness, 0.0))
                best.Place = Gp3(spot)
            Next
        Next
        Return best
    End Function

    Private Shared Function IsHole(hit As SceneHit) As Boolean
        Return hit.Found AndAlso hit.Sheet IsNot Nothing AndAlso hit.Piece.Patch.Rim AndAlso hit.Piece.Patch.LoopIndex > 0 AndAlso hit.Piece.Patch.WallIndex >= 0
    End Function

    ''' <summary>Ava kõik küljed või muu osa ise (esiletõstmisel värvitakse ava tervikuna).</summary>
    Private Function Siblings(piece As ScenePiece) As IEnumerable(Of ScenePiece)
        If piece.Tube IsNot Nothing AndAlso piece.Tube.Face = TubeFace.Outside Then
            ' Ümartoru külg on üks pind, kuigi pilt on mitmes tükis.
            Dim whole = Tubes().Select(Function(one) (one.Body, SceneOf(one.Item).Pieces)).FirstOrDefault(Function(one) one.Pieces.Contains(piece))
            If whole.Body IsNot Nothing AndAlso whole.Body.Tube.Part.Shape = TubeShape.Round Then Return whole.Pieces.Where(Function(one) one.Tube.Face = TubeFace.Outside)
        End If
        If piece.Patch Is Nothing OrElse Not piece.Patch.Rim OrElse piece.Patch.LoopIndex = 0 Then Return {piece}
        For Each item In SceneItems()
            Dim pieces = SceneOf(item)?.Pieces
            If pieces Is Nothing OrElse Not pieces.Contains(piece) Then Continue For
            Return pieces.Where(Function(one) one.Patch IsNot Nothing AndAlso one.Patch.Rim AndAlso one.Patch.WallIndex = piece.Patch.WallIndex AndAlso one.Patch.LoopIndex = piece.Patch.LoopIndex)
        Next
        Return {piece}
    End Function

    ''' <summary>Ava järjekorranumber ja mõõdud seina telgedel.</summary>
    Private Function HoleOf(hit As SceneHit, ByRef index As Integer, ByRef room As SheetPart.WallRoom) As SheetPart.HoleShape
        index = hit.Sheet.Part.CutoutAt(hit.Flat)
        If index < 0 Then Return Nothing
        room = RoomOf(hit)
        Return hit.Sheet.Part.HoleAt(index, room.U, room.N)
    End Function

    ' ---------- avad ----------

    Private holeSize As Double = 10
    Private squareSize As New DPoint(40, 20)
    Private slotSize As New DPoint(20, 8)

    ''' <summary>Ring-, nelinurkne või pikkava seinale: suurus jääb kehtima, iga klõps teeb ühe ava. Koht: klõps või X,Y seina nurgast.</summary>
    Private Iterator Function StepsHole(kind As SheetPart.HoleKind) As IEnumerable(Of CadStep)
        Dim round = kind = SheetPart.HoleKind.Round
        Do
            Dim size = If(round, New DPoint(holeSize, holeSize), If(kind = SheetPart.HoleKind.Slot, slotSize, squareSize))
            Dim shape = Function(hit As SceneHit, p As DPoint) As List(Of DraftCurve)
                            Dim room = RoomOf(hit)
                            Return SheetPart.HoleCurves(kind, p, room.U, room.N, size.X, size.Y)
                        End Function
            Dim problem = ""
            Dim ask As New CadStep With {.Lead = If(round, "Ø " & Mm(size.X), Mm(size.X) & " × " & Mm(size.Y)),
                .Prompt = If(round, "Klõpsa ava keskpunkti või sisesta X,Y seina nurgast. Uus arv muudab läbimõõtu.", "Klõpsa ava keskpunkti või sisesta X,Y seina nurgast. Kaks arvu (40 20) muudavad suurust."),
                .WantsPlace = AddressOf IsWallFace, .WantsValue = True, .WantsSize = Not round, .Refusal = "Ava läheb seina tasasele pinnale.",
                .Live = Function(action) If(action.Under.Found, action.Under.Sheet.Part.WithCutout(shape(action.Under, action.Pointer), problem), Nothing),
                .Reading = AddressOf WallReading}
            Yield ask
            If ask.Gave = StepAnswer.Value Then
                Dim given = ask.Numbers.Select(Function(value) Math.Abs(value)).Where(Function(value) value > 0).ToList()
                If given.Count = 0 Then
                    Say("Suurus peab olema nullist suurem.")
                    Continue Do
                End If
                Dim wanted = New DPoint(given(0), If(given.Count > 1, given(1), If(kind = SheetPart.HoleKind.Slot, size.Y, given(0))))
                If round Then holeSize = given(0) Else If kind = SheetPart.HoleKind.Slot Then slotSize = wanted Else squareSize = wanted
                Continue Do
            End If
            Dim body = ask.Target.Sheet
            Dim made = body.Part.WithCutout(shape(ask.Target, ask.Spot), problem)
            If made Is Nothing Then Say(problem) Else PlaceSheet(made, ask.Target.Item, body.Spread IsNot Nothing)
        Loop
    End Function

    Private Function PickHole(prompt As String) As CadStep
        Return New CadStep With {.Prompt = prompt, .WantsHole = True, .WantsPlace = AddressOf IsHole, .NearRims = True, .Refusal = "Klõpsa ava serva.",
            .Reading = Function(action) If(action.Under.Found, {DescribePiece(action.Under)}, Nothing)}
    End Function

    ''' <summary>Ava uude kohta: hiirega või X,Y seina nurgast.</summary>
    Private Iterator Function StepsMoveHole(Optional given As SceneHit = Nothing) As IEnumerable(Of CadStep)
        Dim start = given
        Do
            If Not start.Found Then
                Dim pick = PickHole("Klõpsa ava, mida nihutada, või lohista seda.")
                pick.Grabs = True
                Yield pick
                start = pick.Target
            End If
            Dim hit = start
            start = Nothing
            Dim index = 0, room As SheetPart.WallRoom = Nothing, problem = ""
            Dim old = HoleOf(hit, index, room)
            If old Is Nothing Then Continue Do
            Dim make = Function(target As SceneHit, p As DPoint) As SheetPart
                           If Not target.Found OrElse target.Item IsNot hit.Item Then Return Nothing
                           Dim now = RoomOf(target)
                           Return hit.Sheet.Part.WithHoleChanged(index, New SheetPart.HoleShape With {.Kind = old.Kind, .Center = p, .U = now.U, .N = now.N, .Wide = old.Wide, .Deep = old.Deep}, problem)
                       End Function
            Dim ask As New CadStep With {.Prompt = "Klõpsa ava uut keskpunkti või sisesta X,Y seina nurgast.", .WholeWall = True, .WantsPlace = AddressOf IsWallFace, .Holds = True, .LiveFor = hit.Item,
                .Refusal = "Ava läheb seina tasasele pinnale.", .Live = Function(action) make(action.Under, action.Pointer), .Reading = AddressOf WallReading}
            Yield ask
            Dim made = make(ask.Target, ask.Spot)
            If made Is Nothing Then Say(If(problem = "", "Ava läheb seina tasasele pinnale.", problem)) Else PlaceSheet(made, hit.Item, hit.Sheet.Spread IsNot Nothing)
            If given.Found Then Return
        Loop
    End Function

    ''' <summary>Avade rida või võrk olemasolevast avast.</summary>
    Private Iterator Function StepsGrid3D() As IEnumerable(Of CadStep)
        Do
            Dim pick = PickHole("Klõpsa ava, mida korrata.")
            Yield pick
            Dim hit = pick.Target, index = 0, room As SheetPart.WallRoom = Nothing
            If HoleOf(hit, index, room) Is Nothing Then Continue Do
            scenePicked.Clear()
            scenePicked.AddRange(Siblings(hit.Piece))
            Dim ask As New CadStep With {.Prompt = "Sisesta avade arv ja samm piki seina, soovi korral ka arv ja samm risti (näiteks 4 50 või 4 50 2 30; miinus = teisele poole).", .WantsValue = True, .WantsSeveral = True, .Holds = True}
            Yield ask
            scenePicked.Clear()
            If ask.Numbers.Count < 2 OrElse ask.Numbers(0) < 1 Then
                Say("Vaja on vähemalt avade arvu ja sammu, näiteks 4 50.")
                Continue Do
            End If
            Dim several = Function(at As Integer) CInt(Math.Min(500, Math.Max(1, Math.Round(ask.Numbers(at)))))
            Dim missed = 0
            Dim made = hit.Sheet.Part.WithCopies(index, SheetPart.GridMoves(room.U, room.N, several(0), ask.Numbers(1), If(ask.Numbers.Count > 2, several(2), 1), If(ask.Numbers.Count > 3, ask.Numbers(3), ask.Numbers(1))), missed)
            If PlaceSheet(made, hit.Item, hit.Sheet.Spread IsNot Nothing) AndAlso missed > 0 Then SayMissed(missed)
        Loop
    End Function

    Private Sub SayMissed(missed As Integer)
        Say(DxfSorter.UiText.Translate("Detailist välja või paindele jäi avasid:") & " " & missed.ToString(Globalization.CultureInfo.CurrentCulture) & ". " & DxfSorter.UiText.Translate("Need jäid tegemata."))
    End Sub

    Private ringCount As Integer = 6

    ''' <summary>Avad ringil: ava, siis ringi keskpunkt; arv muudab avade arvu.</summary>
    Private Iterator Function StepsRing3D() As IEnumerable(Of CadStep)
        Do
            Dim pick = PickHole("Klõpsa ava, mida ringil korrata.")
            Yield pick
            Dim hit = pick.Target, index = 0, room As SheetPart.WallRoom = Nothing
            Dim shape = HoleOf(hit, index, room)
            If shape Is Nothing Then Continue Do
            Dim made As SheetPart = Nothing, missed = 0
            Do
                Dim ask As New CadStep With {.Lead = ringCount.ToString(Globalization.CultureInfo.CurrentCulture) & " ×", .Prompt = "Klõpsa ringi keskpunkti või sisesta X,Y seina nurgast. Uus arv muudab avade arvu.",
                    .WholeWall = True, .WantsPlace = AddressOf IsWallFace, .WantsValue = True, .Holds = True, .LiveFor = hit.Item, .Refusal = "Klõpsa sama seina pinnal.",
                    .Live = Function(action) If(action.Under.Found AndAlso action.Pointer.DistanceTo(shape.Center) > 0.5, hit.Sheet.Part.WithCopies(index, SheetPart.RingMoves(action.Pointer, ringCount), missed), Nothing),
                    .Reading = Function(action) If(action.Under.Found, {"Ø " & Mm(2 * action.Pointer.DistanceTo(shape.Center))}.Concat(WallReading(action)).ToList(), Nothing)}
                Yield ask
                If ask.Gave = StepAnswer.Value Then
                    If ask.Number >= 2 AndAlso ask.Number <= 360 Then ringCount = CInt(Math.Round(ask.Number)) Else Say("Avade arv peab olema 2 kuni 360.")
                    Continue Do
                End If
                If ask.Spot.DistanceTo(shape.Center) < 0.5 Then
                    Say("Ringi keskpunkt ei saa olla ava keskel.")
                    Continue Do
                End If
                made = hit.Sheet.Part.WithCopies(index, SheetPart.RingMoves(ask.Spot, ringCount), missed)
                Exit Do
            Loop
            If PlaceSheet(made, hit.Item, hit.Sheet.Spread IsNot Nothing) AndAlso missed > 0 Then SayMissed(missed)
        Loop
    End Function

    ' ---------- nurgad ----------

    Private roundSize As Double = 5
    Private bevelSize As Double = 5

    ''' <summary>Lehe või seina nurga ümardus või faas; Enter teeb kõik välisnurgad, 0 võtab nurga tagasi.</summary>
    Private Iterator Function StepsCorner(chamfer As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim size = If(chamfer, bevelSize, roundSize)
            Dim near = Function(hit As SceneHit) As DPoint?
                           If hit.Sheet Is Nothing OrElse hit.Piece.Patch.WallIndex < 0 Then Return Nothing
                           Dim place = hit.Flat
                           Dim known = hit.Sheet.Part.RoundedAt(place)
                           If known.HasValue Then Return known
                           Dim spots = hit.Sheet.Part.CornerSpots()
                           If spots.Count = 0 Then Return Nothing
                           Dim best = spots.OrderBy(Function(p) p.DistanceTo(place)).First()
                           Return If(best.DistanceTo(place) < PixelsToMm(60), best, CType(Nothing, DPoint?))
                       End Function
            Dim ask As New CadStep With {.Lead = If(chamfer, Mm(size) & " × 45°", "R " & Mm(size)), .WantsPlace = Function(hit) hit.Sheet IsNot Nothing, .NearRims = True, .SnapPlace = near,
                .Prompt = If(chamfer, "Klõpsa nurka, mida faasida. Uus arv muudab suurust, Enter = kõik välisnurgad, 0 = nurk tagasi teravaks.", "Klõpsa nurka, mida ümardada. Uus arv muudab raadiust, Enter = kõik välisnurgad, 0 = nurk tagasi teravaks."),
                .WantsValue = True, .WantsBlank = True, .Refusal = "Siin ei ole nurka.",
                .Live = Function(action) If(action.Under.Found, action.Under.Sheet.Part.WithCorner(action.Pointer, size, chamfer), Nothing)}
            Yield ask
            If ask.Gave = StepAnswer.Value Then
                If ask.Number < 0 Then Say("Suurus ei tohi olla miinusega.") Else If chamfer Then bevelSize = ask.Number Else roundSize = ask.Number
                Continue Do
            End If
            If ask.Gave = StepAnswer.Blank Then
                Dim found = Sheets()
                If found.Count <> 1 Then
                    Say(If(found.Count = 0, "Mudelis ei ole lehtdetaili.", "Mudelis on mitu lehtdetaili: klõpsa nurki ühekaupa."))
                    Continue Do
                End If
                Dim part = found(0).Body.Part
                If size = 0 Then
                    part = part.Copy()
                    part.Corners.Clear()
                Else
                    ' Nurk, kuhu see suurus ei mahu, jääb teravaks; teised tehakse ära.
                    Dim missed = 0
                    For Each p In part.CornerSpots(True)
                        Dim tried = part.WithCorner(p, size, chamfer)
                        If Folds(tried) Then part = tried Else missed += 1
                    Next
                    If missed > 0 Then Say(DxfSorter.UiText.Translate("Nurki, kuhu see suurus ei mahtunud:") & " " & missed.ToString(Globalization.CultureInfo.CurrentCulture) & ".")
                End If
                PlaceSheet(part, found(0).Item, found(0).Body.Spread IsNot Nothing)
                Continue Do
            End If
            PlaceSheet(ask.Target.Sheet.Part.WithCorner(ask.Spot, size, chamfer), ask.Target.Item, ask.Target.Sheet.Spread IsNot Nothing)
        Loop
    End Function

    Private Shared Function Folds(part As SheetPart) As Boolean
        Try
            part.Fold("")
            Return True
        Catch ex As InvalidDataException
            Return False
        End Try
    End Function

    ' ---------- äärepaine ----------

    Private hemSize As Double = 10
    Private hemOver As Boolean = True

    ''' <summary>Kinnine äärepaine (180°, kokku pressitud): iga klõps servale teeb ühe.</summary>
    Private Iterator Function StepsHem() As IEnumerable(Of CadStep)
        Do
            Dim make = Function(hit As SceneHit) As SheetPart
                           If Not IsFreeRim(hit) Then Return Nothing
                           Dim side = hit.Piece.Patch.Side
                           Return hit.Sheet.Part.WithFlange(New DPoint(side.AX, side.AY), New DPoint(side.BX, side.BY), hemSize, 180, 0.1, hemOver, sheetFromStart, sheetFromEnd, True)
                       End Function
            Dim ask As New CadStep With {.Lead = Mm(hemSize) & If(hemOver, " ↑", " ↓"), .Prompt = "Klõpsa serva, mis tagasi keerata. Uus arv muudab ääre laiust; miinus = alla.", .WantsPlace = AddressOf IsFreeRim, .NearRims = True,
                .WantsValue = True, .Refusal = "Siin ei ole sirget vaba serva.", .Live = Function(action) make(action.Under), .LiveWall = Function(part) part.Flanges(part.Flanges.Count - 1).Id,
                .Reading = Function(action) If(action.Under.Found, {DescribePiece(action.Under)}, Nothing)}
            Yield ask
            If ask.Gave = StepAnswer.Value Then
                Dim least = New SheetPart With {.Thickness = sheetThickness}.LeastHeight(New SheetPart.Flange With {.Angle = 180, .Radius = 0.1})
                If Math.Abs(ask.Number) < least Then
                    Say(DxfSorter.UiText.Translate("Ääre laius peab olema vähemalt") & " " & Mm(least) & " mm.")
                Else
                    hemSize = Math.Abs(ask.Number)
                    hemOver = ask.Number > 0
                End If
                Continue Do
            End If
            PlaceSheet(make(ask.Target), ask.Target.Item, ask.Target.Sheet.Spread IsNot Nothing)
        Loop
    End Function
End Class
