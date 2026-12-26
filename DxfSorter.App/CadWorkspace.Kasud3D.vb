Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Bending
Imports DxfSorter.Drafting

' 1.40.0: 3D mudeli lehtdetaili käsud. Samad reeglid mis 2D-s: juhis ja sisestus on lõuendi all käsureal, tulemus on enne klõpsu detaili
' küljes näha, arv + Enter annab täpse mõõdu, Esc lõpetab. Mõõdud on nii, nagu tema BySoft Designeris ja joonistel: seina kõrgus on
' välismõõt ja vaikimisi jääb plaadi välismõõt samaks ("materjal sees").
Partial Friend NotInheritable Class CadWorkspace

    ' ---------- hiir ruumis ----------

    ''' <summary>Koht teljel, mis on hiirekiirele kõige lähemal (mm telje algusest).</summary>
    Private Function AlongAxis(from As GeoPoint, direction As GeoVector, at As System.Drawing.Point) As Double
        Dim ray = cad.CadFrame.ActiveView.Projection.PointBeam(at)
        Dim u = direction.Normalized, v = ray.Direction.Normalized
        Dim w = from - ray.Location
        Dim b = u * v, d = u * w, e = v * w
        Dim span = 1 - b * b
        If span < 0.0005 Then Return 0
        Return (b * e - d) / span
    End Function

    ''' <summary>Ümardussamm hiirega antud mõõdule praeguse suurenduse juures.</summary>
    Private Function MousePace() As Double
        Dim fine = PixelsToMm(3)
        For Each pace In {0.1, 0.5, 1.0, 5.0, 10.0}
            If pace >= fine Then Return pace
        Next
        Return 50
    End Function

    Private Function Rounded(value As Double) As Double
        Dim pace = MousePace()
        Return Math.Round(Math.Round(value / pace) * pace, 6)
    End Function

    Private ghostKey As String = ""

    ''' <summary>3D sammu hiir: mis on hiire all, mis väärtuse see annab ja milline tulemus tuleks.</summary>
    Friend Sub FollowSpace(action As StepAction, at As System.Drawing.Point)
        Dim ask = action.Current
        If ask.Slider IsNot Nothing Then
            action.Slid = ask.Slider(at)
            sceneHover = Nothing
        ElseIf ask.WantsPlace IsNot Nothing Then
            action.Under = If(ask.WholeWall, HitWall(at), If(ask.WantsHole, HoleFor(ask, at), HitScene(at, ask.WantsPlace, ask.NearRims)))
            If ask.OrHole Then
                Dim ring = HoleFor(ask, at)
                If ring.Found Then action.Under = ring
            End If
            If ask.SnapPlace IsNot Nothing AndAlso action.Under.Found Then
                Dim spot = ask.SnapPlace(action.Under)
                If spot.HasValue Then action.Pointer = spot.Value Else action.Under = Nothing
            End If
            sceneHover = If(Not ask.ShowsResult OrElse ask.NearRims, action.Under.Piece, Nothing)
            If action.Under.Found Then
                If ask.SnapPlace Is Nothing AndAlso Not ask.WantsHole AndAlso IsWallFace(action.Under) Then
                    action.Pointer = WallSpot(action.Under)
                    lastWallIndex = action.Under.Piece.Patch.WallIndex
                    lastWallTop = action.Under.Piece.Patch.Top
                End If
                If action.Under.Tube IsNot Nothing AndAlso action.Under.Piece.Tube.Face = TubeFace.Outside Then
                    action.Pointer = TubeSpot(action.Under)
                    lastTube = action.Under
                End If
                ShowSpot(action.Under)
            End If
        Else
            Dim p = PlaceAt(at)
            action.RawPointer = p
            Dim snapped = FindSnap(p, Nothing)
            action.Pointer = If(snapped.Found AndAlso snapped.Kind <> SnapKind.Online, Dp(snapped.Spot), New DPoint(Rounded(p.X), Rounded(p.Y)))
            If ask.Straighten IsNot Nothing Then action.Pointer = ask.Straighten(action.Pointer)
        End If
        action.MousePointer = action.Pointer
        action.UseTyped()
        If Not ask.ShowsResult Then
            ClearGhost()
            Return
        End If
        Dim key = action.Slid.ToString("R", Globalization.CultureInfo.InvariantCulture) & "|" & action.Pointer.X.ToString("R", Globalization.CultureInfo.InvariantCulture) & "|" & action.Pointer.Y.ToString("R", Globalization.CultureInfo.InvariantCulture) & "|" &
            If(action.Under.Found, Runtime.CompilerServices.RuntimeHelpers.GetHashCode(action.Under.Piece), 0) & "|" & Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ask)
        If key = ghostKey Then Return
        ghostKey = key
        If ask.LiveTube Is Nothing Then
            ShowGhost(ask, SafeLive(ask, action), If(ask.LiveFor, action.Under.Item))
        Else
            ShowTubeGhost(ask, ask.LiveTube(action), If(ask.LiveFor, action.Under.Item))
        End If
    End Sub

    ' Ava lehtdetailil või torul, mis sellele sammule sobib.
    Private Function HoleFor(ask As CadStep, at As System.Drawing.Point) As SceneHit
        Dim found = HoleUnder(at, True)
        If found.Found AndAlso ask.WantsPlace(found) Then Return found
        found = TubeHoleUnder(at)
        Return If(found.Found AndAlso ask.WantsPlace(found), found, Nothing)
    End Function

    Private Sub ShowTubeGhost(ask As CadStep, tube As TubeItem, instead As IGeoObject)
        sceneGhost = Nothing
        sceneGhostOf = Nothing
        ' Teostamatut toru ei näidata: põhjuse ütleb klõps.
        If tube Is Nothing OrElse tube.Part.Problem() <> "" Then Return
        Dim fresh = SceneOfTube(tube, New TubeMesh(tube.Part))
        For Each piece In fresh.Pieces
            If instead Is Nothing Then
                piece.Colour = Blend(piece.Colour, HoverInk, 0.6)
            ElseIf ask.LiveMark IsNot Nothing AndAlso ask.LiveMark(piece.Tube) Then
                piece.Colour = Blend(piece.Colour, HoverInk, 0.65)
            End If
        Next
        sceneGhost = fresh
        sceneGhostOf = instead
    End Sub

    Private Shared Function SafeLive(ask As CadStep, action As StepAction) As SheetPart
        Try
            Return ask.Live(action)
        Catch ex As InvalidDataException
            Return Nothing
        End Try
    End Function

    Private Sub ShowGhost(ask As CadStep, part As SheetPart, instead As IGeoObject)
        sceneGhost = Nothing
        sceneGhostOf = Nothing
        If part Is Nothing Then Return
        Try
            Dim old = SheetOf(instead)
            Dim folded = If(old?.Spread IsNot Nothing, part.Unfolded(), part).Fold("")
            Dim fresh = SceneOfFold(folded)
            ' Muutuv sein on kollane, muu detail jääb oma värvi. Uus leht on üleni kollane.
            Dim wanted = If(ask.LiveWall Is Nothing, -1, ask.LiveWall(part))
            If instead Is Nothing Then
                For Each piece In fresh.Pieces
                    piece.Colour = Blend(piece.Colour, HoverInk, 0.6)
                Next
            ElseIf wanted >= 0 AndAlso old?.Spread Is Nothing Then
                Dim owners = part.Flatten().Owners
                For Each piece In fresh.Pieces
                    Dim patch = piece.Patch
                    Dim path = If(patch.WallIndex >= 0, folded.Walls(patch.WallIndex).Path, Nothing)
                    Dim owner = If(patch.BendIndex >= 0, owners(patch.BendIndex), If(path.Count = 0, 0, owners(path(path.Count - 1))))
                    If owner = wanted Then piece.Colour = Blend(piece.Colour, HoverInk, 0.65)
                Next
            End If
            sceneGhost = fresh
            sceneGhostOf = instead
        Catch ex As InvalidDataException
            ' Selles kohas detaili teha ei saa: näha jääb endine kuju, põhjuse ütleb klõps.
        End Try
    End Sub

    Private Shared Function Blend(a As System.Drawing.Color, b As System.Drawing.Color, share As Double) As System.Drawing.Color
        Dim mix = Function(x As Integer, y As Integer) CInt(x + (y - x) * share)
        Return System.Drawing.Color.FromArgb(mix(a.R, b.R), mix(a.G, b.G), mix(a.B, b.B))
    End Function

    Private lastWallIndex As Integer
    Private lastWallTop As Boolean

    ''' <summary>Sein, mille kohal hiir viimati oli (hiir võib praegu olla äsja tehtud ava kohal).</summary>
    Friend Function LastWall() As SceneHit
        Dim side = LastTubeSide()
        If side.Found AndAlso RunningSteps()?.Current?.LiveTube IsNot Nothing Then Return side
        For Each one In Sheets()
            Dim piece = SceneOf(one.Item).Pieces.FirstOrDefault(Function(found) found.Patch IsNot Nothing AndAlso Not found.Patch.Rim AndAlso found.Patch.WallIndex = lastWallIndex AndAlso found.Patch.Top = lastWallTop)
            If piece IsNot Nothing Then Return New SceneHit With {.Found = True, .Item = one.Item, .Piece = piece, .Sheet = one.Body, .Place = Middle(piece)}
        Next
        Return Nothing
    End Function

    Friend Sub ClearGhost()
        ghostKey = ""
        sceneGhost = Nothing
        sceneGhostOf = Nothing
    End Sub

    ' ---------- leht ----------

    ''' <summary>Uus leht: laius ja sügavus käsurealt või kaks nurka põrandal.</summary>
    Private Iterator Function StepsPlate() As IEnumerable(Of CadStep)
        Dim make = Function(a As DPoint, b As DPoint) As SheetPart
                       Dim left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X), bottom = Math.Min(a.Y, b.Y), top = Math.Max(a.Y, b.Y)
                       If right - left < 0.5 OrElse top - bottom < 0.5 Then Return Nothing
                       Dim c = {New DPoint(left, bottom), New DPoint(right, bottom), New DPoint(right, top), New DPoint(left, top)}
                       Dim part = SheetPart.Plate(Enumerable.Range(0, 4).Select(Function(k) DraftCurve.Line(c(k), c((k + 1) Mod 4))).ToList(), Array.Empty(Of List(Of DraftCurve))(), sheetThickness)
                       If part IsNot Nothing Then
                           part.KFactor = sheetNeutral
                           part.Joint = sheetJoint
                           part.Material = sheetMaterial
                       End If
                       Return part
                   End Function
        Dim first As New CadStep With {.Prompt = "Sisesta lehe pikkus ja laius (300 200 või 300x200) või klõpsa esimest nurka põrandal.", .WantsFloor = True, .WantsSpot = True, .FreeSpot = True, .WantsSize = True}
        Yield first
        Dim corner = New DPoint(0, 0), other As DPoint
        If first.Gave = StepAnswer.Value Then
            Dim size = first.Numbers.Select(Function(value) Math.Abs(value)).ToList()
            other = New DPoint(size(0), If(size.Count > 1, size(1), size(0)))
        Else
            corner = first.Spot
            Dim last As New CadStep With {.Prompt = "Klõpsa vastasnurka või sisesta pikkus ja laius.", .WantsFloor = True, .WantsSpot = True, .FreeSpot = True, .WantsSize = True, .Base = corner, .Holds = True,
                .Live = Function(action) make(corner, action.Pointer), .Reading = Function(action) {Mm(Math.Abs(action.Pointer.X - corner.X)) & " × " & Mm(Math.Abs(action.Pointer.Y - corner.Y))}}
            Yield last
            If last.Gave = StepAnswer.Value Then
                ' Ainult üks arv: ruut.
                other = corner + New DPoint(last.Number, Math.Abs(last.Number))
            Else
                other = last.Spot
            End If
        End If
        Dim made = make(corner, other)
        If made Is Nothing Then
            Say("Leht on liiga väike.")
            Return
        End If
        Dim empty = Sheets().Count = 0 AndAlso SceneItems().Count = 0
        If PlaceSheet(made) AndAlso empty Then FitScene()
    End Function

    ''' <summary>
    ''' Sein: klõps servale (või lohistamine sellest), siis kõrgus hiirega üles või alla või arv ja Enter (miinus = alla). Nurk, raadius,
    ''' asend ja otste nihe tulevad paneelilt.
    ''' </summary>
    Private Iterator Function StepsWall(Optional given As SceneHit = Nothing) As IEnumerable(Of CadStep)
        Dim start = given
        Do
            If Not start.Found Then
                Dim pick As New CadStep With {.Prompt = "Klõpsa serva, kuhu sein tuleb, või lohista sellest üles või alla.", .WantsPlace = AddressOf IsFreeRim, .NearRims = True, .Grabs = True,
                    .Refusal = "Siin ei ole sirget vaba serva.", .Reading = Function(action) If(action.Under.Found, {DescribePiece(action.Under)}, Nothing)}
                Yield pick
                start = pick.Target
            End If
            Dim hit = start
            start = Nothing
            Dim body = hit.Sheet, item = hit.Item, side = hit.Piece.Patch.Side
            Dim a As New DPoint(side.AX, side.AY), b As New DPoint(side.BX, side.BY)
            Dim t = body.Part.Thickness
            Dim probe As New SheetPart With {.Thickness = t, .KFactor = body.Part.KFactor}
            Dim least = probe.LeastHeight(New SheetPart.Flange With {.Angle = sheetAngle, .Radius = sheetRadius})
            Dim fit = Function(value As Double) If(value < 0, -1, 1) * Math.Max(Math.Ceiling(least * 10) / 10, Math.Abs(value))
            Dim make = Function(value As Double) body.Part.WithFlange(a, b, Math.Abs(fit(value)), sheetAngle, sheetRadius, value >= 0, sheetFromStart, sheetFromEnd, sheetInside)
            ' Telg seina suunas: 90° juures plaadiga risti, muu nurga juures kaldu väljapoole.
            Dim wall = body.Shown.Walls(side.WallIndex)
            Dim mid = 0.5 * (a + b), outward = -1.0 * (b - a).Unit().Left()
            Dim origin = Gp3(wall.Place(mid.X, mid.Y, t / 2)), normal = Gv3(wall.Normal), away = outward.X * Gv3(wall.X) + outward.Y * Gv3(wall.Y)
            Dim turn = Math.Min(sheetAngle, 150) * Math.PI / 180
            Dim upward = Math.Sin(turn) * normal + Math.Cos(turn) * away, downward = -Math.Sin(turn) * normal + Math.Cos(turn) * away
            Dim size As New CadStep With {.Prompt = "Vii hiir üles või alla ja klõpsa, või sisesta seina kõrgus (välismõõt; miinus = alla).", .WantsValue = True, .WantsBlank = True, .Holds = True, .LiveFor = item,
                .Slider = Function(at)
                              Dim rise = AlongAxis(origin, upward, at), fall = AlongAxis(origin, downward, at)
                              Return fit(If(rise >= fall, Rounded(rise + t / 2), -Rounded(fall + t / 2)))
                          End Function,
                .Live = Function(action) make(action.Slid), .LiveWall = Function(part) part.Flanges(part.Flanges.Count - 1).Id,
                .Ruler = Function(action) {origin, origin + (Math.Abs(action.Slid) - t / 2) * If(action.Slid >= 0, upward, downward)}, .Reading = Function(action) {Mm(Math.Abs(action.Slid)) & "   " & sheetAngle.ToString("0.##", Globalization.CultureInfo.CurrentCulture) & "°"}}
            If sheetHeight <> 0 Then size.Lead = "Enter = " & Mm(sheetHeight)
            Yield size
            Dim wanted = If(size.Gave = StepAnswer.Blank, If(sheetHeight = 0, 20, sheetHeight), size.Number)
            If wanted = 0 Then
                Say("Seina kõrgus peab olema nullist erinev.")
                Continue Do
            End If
            If Math.Abs(wanted) < least Then Say("Seina kõrgus on painde jaoks liiga väike: sein tehti väikseima võimaliku kõrgusega.")
            If PlaceSheet(make(wanted), item, body.Spread IsNot Nothing) Then sheetHeight = fit(wanted)
        Loop
    End Function

    ''' <summary>Serva tõmbamine: põhiplaat suuremaks või väiksemaks, seina kõrgus või laius.</summary>
    Private Iterator Function StepsPull(Optional given As SceneHit = Nothing) As IEnumerable(Of CadStep)
        Dim start = given
        Do
            If Not start.Found Then
                Dim pick As New CadStep With {.Prompt = "Klõpsa serva, mida tõmmata, või lohista seda.", .WantsPlace = AddressOf IsFreeRim, .NearRims = True, .Grabs = True, .Refusal = "Siin ei ole sirget vaba serva.",
                    .Reading = Function(action) If(action.Under.Found, {DescribePiece(action.Under)}, Nothing)}
                Yield pick
                start = pick.Target
            End If
            Dim hit = start
            start = Nothing
            Dim body = hit.Sheet, item = hit.Item, side = hit.Piece.Patch.Side
            Dim a As New DPoint(side.AX, side.AY), b As New DPoint(side.BX, side.BY)
            Dim wall = body.Shown.Walls(side.WallIndex)
            Dim mid = 0.5 * (a + b), outward = -1.0 * (b - a).Unit().Left()
            Dim origin = Gp3(wall.Place(mid.X, mid.Y, body.Part.Thickness / 2)), away = outward.X * Gv3(wall.X) + outward.Y * Gv3(wall.Y)
            Dim far As New CadStep With {.Prompt = "Vii hiir uude kohta ja klõpsa, või sisesta nihe (pluss = suuremaks, miinus = väiksemaks).", .WantsValue = True, .Holds = True, .LiveFor = item,
                .Slider = Function(at) Rounded(AlongAxis(origin, away, at)), .Live = Function(action) If(action.Slid = 0, Nothing, body.Part.Pulled(a, b, action.Slid)),
                .Ruler = Function(action) {origin, origin + action.Slid * away}, .LiveWall = Function(part) If(body.Part.OwnerAt(mid + 0.01 * (b - a).Unit().Left()) = 0, -1, body.Part.OwnerAt(mid + 0.01 * (b - a).Unit().Left())),
                .Reading = Function(action) {If(action.Slid > 0, "+", "") & Mm(action.Slid)}}
            Yield far
            If far.Number = 0 Then Continue Do
            Dim made = body.Part.Pulled(a, b, far.Number)
            If made Is Nothing Then Say("Seda serva ei saa nii palju tõmmata.") Else PlaceSheet(made, item, body.Spread IsNot Nothing)
        Loop
    End Function

    ' ---------- kustutamine ----------

    ''' <summary>Klõpsatud sein (koos selle küljes olevaga) või ava ära.</summary>
    Private Iterator Function StepsErase3D() As IEnumerable(Of CadStep)
        Do
            Dim ask As New CadStep With {.Prompt = "Klõpsa seina, painet või ava serva, mis kustutada.", .WantsPlace = Function(hit) hit.Sheet IsNot Nothing AndAlso (WallOf(hit) > 0 OrElse hit.Piece.Patch.LoopIndex > 0),
                .Refusal = "Põhiplaati nii ei kustutata: terve detaili kustutab Delete, kui see on valitud."}
            Yield ask
            Dim made = Reduced(ask.Target)
            If made Is Nothing Then Say("Seda ei saa kustutada.") Else PlaceSheet(made, ask.Target.Item, ask.Target.Sheet.Spread IsNot Nothing)
        Loop
    End Function

    Private Shared Function Reduced(hit As SceneHit) As SheetPart
        If hit.Piece.Patch.LoopIndex > 0 Then Return hit.Sheet.Part.WithoutCutout(hit.Sheet.Part.CutoutAt(hit.Flat))
        Dim wall = WallOf(hit)
        Return If(wall > 0, hit.Sheet.Part.Without(wall), Nothing)
    End Function

    ''' <summary>Delete: valitud sein või ava; põhiplaadi pinna valikul terve detail (enne küsitakse).</summary>
    Private Sub RemovePicked()
        If pickedHit.Found AndAlso pickedHit.Tube IsNot Nothing Then
            RemovePickedTube()
            Return
        End If
        If Not pickedHit.Found OrElse pickedHit.Sheet Is Nothing Then Return
        Dim hit = pickedHit
        Dim made = Reduced(hit)
        If made IsNot Nothing Then
            PickNothing()
            PlaceSheet(made, hit.Item, hit.Sheet.Spread IsNot Nothing)
        ElseIf UiMessage.Show(Me, "Valitud on põhiplaat. Kas kustutan terve detaili?", "Joonestus", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
            PickNothing()
            AsOneStep(Sub() DrawingModel.Remove(hit.Item))
        End If
        RefreshMarks()
    End Sub

    ' ---------- laotus ----------

    ''' <summary>Laotab detaili samas vaates lahti või voldib tagasi; liikumine kestab pool sekundit.</summary>
    Private Sub ToggleSpread()
        Dim found = Sheets()
        If found.Count = 0 Then
            Say("Mudelis ei ole lehtdetaili.")
            Return
        End If
        StopCommand()
        PickNothing()
        For Each one In found
            Dim open = one.Body.Spread Is Nothing
            Try
                If one.Body.Folded.Bends.Count > 0 Then
                    Dim clock = System.Diagnostics.Stopwatch.StartNew()
                    Do
                        Dim f = Math.Min(1.0, clock.ElapsedMilliseconds / 550.0)
                        Dim share = If(open, 1 - f, f)
                        If f >= 1 Then Exit Do
                        sceneGhost = SceneOfFold(one.Body.Part.Fold("", share:=Math.Max(0.01, share)))
                        sceneGhostOf = one.Item
                        RefreshMarks()
                        cad.Update()
                        Application.DoEvents()
                    Loop
                End If
            Catch ex As InvalidDataException
            End Try
            ClearGhost()
            PlaceSheet(one.Body.Part, one.Item, open)
        Next
        FitScene()
        RefreshMarks()
    End Sub

    ' ---------- mõõtmine ----------

    ''' <summary>Mõõt 3D-s: hiire all serva pikkus, seina suurus, painde nurk ja raadius; kaks klõpsu annavad vahe.</summary>
    Private Iterator Function StepsMeasure3D() As IEnumerable(Of CadStep)
        Do
            Dim first As New CadStep With {.Prompt = "Vii hiir servale, seinale või paindele: mõõt on kohe näha. Klõps ja teine klõps annavad nende vahe.", .WantsPlace = Function(hit) True, .NearRims = True,
                .Reading = Function(action) If(action.Under.Found, {DescribeAny(action.Under)}, Nothing)}
            Yield first
            Dim one = first.Target
            scenePicked.Clear()
            scenePicked.Add(one.Piece)
            Dim second As New CadStep With {.Prompt = "Klõpsa teist serva või pinda.", .WantsPlace = Function(hit) True, .NearRims = True, .Holds = True, .Reading = Function(action) If(action.Under.Found, Between(one, action.Under), Nothing)}
            Yield second
            scenePicked.Clear()
            Report(String.Join("   ", Between(one, second.Target)))
        Loop
    End Function

    Private Function DescribeAny(hit As SceneHit) As String
        If hit.Tube IsNot Nothing Then Return DescribeTube(hit)
        If hit.Sheet IsNot Nothing Then Return DescribePiece(hit)
        Dim round = TryCast(hit.Piece.Face?.Surface, CylindricalSurface)
        Return If(round IsNot Nothing, "Ø " & Mm(2 * round.RadiusX), "X " & Mm(hit.Place.x) & "  Y " & Mm(hit.Place.y) & "  Z " & Mm(hit.Place.z))
    End Function

    Private Function Between(one As SceneHit, two As SceneHit) As IList(Of String)
        Dim result As New List(Of String)
        Dim flat = Function(piece As ScenePiece) piece.Normals.Length > 0 AndAlso piece.Normals.All(Function(n) n.Normalized * piece.Normals(0).Normalized > 0.99999)
        If flat(one.Piece) AndAlso flat(two.Piece) Then
            Dim n = one.Piece.Normals(0).Normalized, other = two.Piece.Normals(0).Normalized
            Dim turn = Math.Abs(n * other)
            If turn > 0.99999 Then
                result.Add(DxfSorter.UiText.Translate("vahe") & " " & Mm(Math.Abs((two.Piece.Points(0) - one.Piece.Points(0)) * n)))
            Else
                result.Add("∠ " & (Math.Acos(Math.Min(1.0, turn)) * 180 / Math.PI).ToString("0.##", Globalization.CultureInfo.CurrentCulture) & "°")
            End If
        End If
        Dim a = CornerNear3(one), b = CornerNear3(two)
        Dim d = b - a
        result.Add(Mm(d.Length) & "   ΔX " & Mm(Math.Abs(d.x)) & "  ΔY " & Mm(Math.Abs(d.y)) & "  ΔZ " & Mm(Math.Abs(d.z)))
        Return result
    End Function

    ' Klõpsatud kohale lähim nurk, kui see on mõne piksli kaugusel; muidu klõpsatud koht ise.
    Private Function CornerNear3(hit As SceneHit) As GeoPoint
        Dim best = hit.Place, reach = PixelsToMm(12)
        For Each line In SceneOf(hit.Item).Lines.Where(Function(row) Not row.Soft)
            For Each p In {line.Points(0), line.Points(line.Points.Length - 1)}
                Dim gap = (p - hit.Place).Length
                If gap < reach Then
                    reach = gap
                    best = p
                End If
            Next
        Next
        Return best
    End Function

    ' ---------- lehtdetail joonisest ja STEP-ist ----------

    ''' <summary>2D joonise kontuur (koos paindejoontega, kui need on oma kihil) lehtdetailiks.</summary>
    ' 3D saki käsk: 2D joonis on samas mudelis. Mitme detaili korral valitakse see 2D joonisel.
    Private Sub SheetFromDrawing()
        Dim pieces = PartPieces()
        Dim parts = DraftParts.Find(pieces.Select(Function(found) found.Curve).ToList())
        If parts.Count > 1 Then
            UiMessage.Show(Me, "Joonisel on mitu detaili. Ava 2D joonis ja kasuta seal käsku Volditud 3D: see küsib, milline neist volditakse.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
        ElseIf parts.Count = 1 Then
            FoldPart(pieces, parts(0))
        Else
            PlateFromDrawing()
        End If
    End Sub

    Private Function PlateFromDrawing(Optional quiet As Boolean = False) As Boolean
        If Not EnsureStarted() Then Return False
        If SceneItems().All(Function(item) SheetOf(item) IsNot Nothing OrElse SceneOf(item) IsNot Nothing) Then
            UiMessage.Show(Me, "Joonisel ei ole kontuuri. Joonesta see enne 2D joonisel või alusta käsuga Uus leht.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return False
        End If
        Try
            Cursor = Cursors.WaitCursor
            Dim source = TempFile("leheks.dxf")
            ExportDrawing(source, True)
            Dim part = PartOfDrawing(source, False)
            Dim body = MakeSheet(part)
            Dim drawn = SceneItems().Where(Function(one) SheetOf(one) Is Nothing AndAlso SceneOf(one) Is Nothing).ToList()
            Dim alone = drawn.Count = SceneItems().Count
            AsOneStep(Sub()
                          ' Joonis asendub detailiga; Ctrl+Z või 2D joonis toob joonise tagasi.
                          For Each item In drawn
                              DrawingModel.Remove(item)
                          Next
                          DrawingModel.Add(body)
                      End Sub)
            If alone Then origins.AddOrUpdate(body, New DrawnOrigin With {.Items = drawn, .Drawing = File.ReadAllBytes(source), .Members = exportOnly, .Neutral = drawnNeutral})
            FollowSheet()
            FitScene()
            RefreshMarks()
            Dim lost = LostNote(SheetOf(body))
            If lost <> "" Then UiMessage.Show(Me, lost, "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return True
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException
            Diagnostics.EventInfo("Joonestus 3D: joonisest ei saanud lehte", ex.Message)
            If Not quiet Then UiMessage.Show(Me, DxfSorter.UiText.Translate("Joonisest ei saanud lehte teha:") & " " & DxfSorter.UiText.Translate(FoldTrouble(ex.Message)), "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Finally
            Cursor = Cursors.Default
        End Try
        Return False
    End Function

    ''' <summary>STEP-fail lehtdetailina; Nothing: ei ole ühe paksusega leht või kuju ei saa samast kirjeldusest tagasi (avaneb kehana).</summary>
    Private Shared Function TrySheet(fileName As String) As SheetPart
        Try
            Return SheetPart.FromStep(fileName)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus 3D: STEP avaneb tavalise kehana", ex.Message, fileName)
            Return Nothing
        End Try
    End Function

    Private Sub ShowOpenedSheet(part As SheetPart, Optional material As String = "")
        ' Painutusest tulnud detail on selle materjaliga, mis seal valitud on.
        If material <> "" Then part.Material = material
        sheetThickness = part.Thickness
        sheetJoint = part.Joint
        If part.Material <> "" Then ChooseMaterial(part.Material)
        ' Tööriista soovitus selle paksuse järgi; detail ise jääb nagu failis (erinevuse korral on paneelil nupp).
        Suggest()
        If material <> "" Then part = ToolFlat(part)
        DrawingModel.Add(MakeSheet(part))
        Dim bends = part.Marks.Where(Function(mark) Not Double.IsNaN(mark.Radius) AndAlso Not part.KeepsRadius(mark.Angle, mark.Radius)).Select(Function(mark) mark.Radius).Concat(part.Flanges.Where(Function(wall) Not part.KeepsRadius(wall.Angle, wall.Radius)).Select(Function(wall) wall.Radius)).ToList()
        If bends.Count > 0 Then
            sheetRadius = bends(0)
            sheetNeutral = part.KFactor
        End If
        KeepStock()
        FillSheetPanel()
        SeeHome()
    End Sub

    ''' <summary>1.44.1: Painutusest tulnud mudeli (STEP, mõõtudest profiil) laotus on failis vaikimisi K-teguriga, Painutus arvutab selle
    ''' aga oma tööriista mahaarvamisega. Siin sama: välismõõdud ja raadiused jäävad, laotus tuleb tööriistast, mille Painutus selle
    ''' raadiuse järgi valib. Muidu näitaks 2D joonis teist toorikut kui Painutuse PL (proovis 154,83 ja 153,68 mm).</summary>
    Private Function ToolFlat(part As SheetPart) As SheetPart
        If Not (toolRadius > 0) OrElse Not (toolNeutral > 0) Then Return part
        Dim radii = part.Marks.Where(Function(mark) Not Double.IsNaN(mark.Radius) AndAlso Not ClosedHem.IsHem(mark.Angle)).Select(Function(mark) mark.Radius).
            Concat(part.Flanges.Where(Function(wall) Not ClosedHem.IsHem(wall.Angle)).Select(Function(wall) wall.Radius)).ToList()
        If radii.Count = 0 Then Return part
        Dim factor = SheetPart.NeutralFor(radii, part.Thickness, toolRadius, toolNeutral, AddressOf DeductionFor)
        If Math.Abs(factor - part.KFactor) < 0.0005 Then Return part
        Try
            Dim made = part.Restocked(part.Thickness, factor, Nothing)
            If made Is Nothing Then Return part
            made.Material = part.Material
            made.Fold("")
            Return made
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException
            Diagnostics.EventInfo("Joonestus 3D: laotust ei saanud tööriista järgi arvutada", ex.Message)
            Return part
        End Try
    End Function

    ''' <summary>
    ''' Lehtdetailina avatud failis võib olla ka jooni (väljapressimise visand, abijoon): need lähevad detaili kõrvale. Lehtdetail pannakse oma
    ''' algasendisse, jooned on faili koordinaatides – kui faili keha ei ole samal kohal, läheksid need lahku. Siis Nothing: fail avaneb tavalise
    ''' kehana koos joontega, kõik õigel kohal. Tühi loend: jooni ei ole.
    ''' </summary>
    Private Function WiresBeside(fileName As String, part As SheetPart, ByRef unread As Boolean) As List(Of IGeoObject)
        Dim wires As New List(Of IGeoObject)
        If Not System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(fileName), "=\s*GEOMETRIC_(CURVE_)?SET\s*\(") Then Return wires
        Dim source = CADability.Project.ReadFromFile(fileName, "stp")?.GetActiveModel()
        If source Is Nothing Then Return wires
        Dim bodies As New List(Of Solid)
        For index = 0 To source.Count - 1
            If TypeOf source(index) Is ICurve Then wires.Add(source(index)) Else If TypeOf source(index) Is Solid Then bodies.Add(DirectCast(source(index), Solid))
        Next
        If wires.Count = 0 Then
            Diagnostics.EventInfo("Joonestus 3D: failis on jooni, mida lugeja ei loe", "", fileName)
            unread = True
            Return wires
        End If
        Dim corners = Function(body As Solid) body.Shells.SelectMany(Function(shell) shell.Edges).SelectMany(Function(edge) {edge.Vertex1.Position, edge.Vertex2.Position}).ToList()
        Dim made = SolidOf(part)
        If bodies.Count <> 1 OrElse made Is Nothing Then Return Nothing
        Dim own = corners(made), edges = made.Shells.SelectMany(Function(shell) shell.Edges).Select(Function(edge) edge.Curve3D).Where(Function(curve) curve IsNot Nothing).ToList()
        ' Painde kaar võib failis olla jagatud teiste sammudega kui siin: tipp peab siis olema samal kaarel, mitte sama kaare tipus.
        Dim onEdge = Function(place As CADability.GeoPoint) edges.Any(Function(curve) (curve.PointAt(Math.Max(0.0, Math.Min(1.0, curve.PositionOf(place)))) - place).Length < 0.01)
        If Not corners(bodies(0)).All(Function(place) own.Any(Function(other) (place - other).Length < 0.01) OrElse onEdge(place)) Then Return Nothing
        For Each wire In wires
            source.Remove(wire)
        Next
        Return wires
    End Function

    ''' <summary>Lahtilaotus 2D joonisena (lõikekontuur kihil 0, paindejooned oma kihil).</summary>
    Private Sub FlatToDrawing()
        Dim found = Sheets()
        If found.Count <> 1 Then
            UiMessage.Show(Me, If(found.Count = 0, "Mudelis ei ole lehtdetaili.", "Mudelis on mitu lehtdetaili: jäta alles üks."), "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            Dim target = TempFile(If(openedName = "", "lahtilaotus", openedName & "_laotus") & ".dxf")
            Dim box = found(0).Body.Shown
            found(0).Body.Part.ToDxf(TextHeightFor(found(0).Body)).Save(target)
            RaiseEvent OpenFlat(target)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 3D: lahtilaotus joonisele", ex)
        End Try
    End Sub

    ''' <summary>Lahtilaotus tuleb avada 2D joonisena.</summary>
    Friend Event OpenFlat(fileName As String)

    ''' <summary>Detaili asemel selle peegelpilt (vasak ja parem pool).</summary>
    Private Sub MirrorSheet()
        Dim found = Sheets()
        If found.Count <> 1 Then
            UiMessage.Show(Me, If(found.Count = 0, "Mudelis ei ole lehtdetaili.", "Mudelis on mitu lehtdetaili: jäta alles üks."), "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        StopCommand()
        PickNothing()
        If PlaceSheet(found(0).Body.Part.Mirrored(), found(0).Item, found(0).Body.Spread IsNot Nothing) Then Report(DxfSorter.UiText.Translate("Detail on nüüd peegelpildis."))
    End Sub

    Private Shared Function TextHeightFor(body As SheetBody) As Double
        Dim outline = body.Part.Flatten().Outline
        Dim span = Math.Max(outline.Max(Function(curve) curve.A.X) - outline.Min(Function(curve) curve.A.X), outline.Max(Function(curve) curve.A.Y) - outline.Min(Function(curve) curve.A.Y))
        Return Math.Max(2.5, Math.Min(10, span / 100))
    End Function
End Class
