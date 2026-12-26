Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Bending
Imports DxfSorter.Drafting

' 1.43.0 (Jüri 25.12.2026: "oleks ka toru joonistamis võimalus see on küll 3d oma"): toru 3D mudelis. Nagu lehtdetail, hoitakse ka toru
' kirjeldusena (TubePart: ristlõige, pikkus, otste lõiked, avad); iga muudatus teeb uue kirjelduse ja vahetab toru ühe sammuna, Ctrl+Z
' toob vana tagasi. Pilt tuleb kohe kirjeldusest (TubeMesh), täpne tahkis tehakse salvestamisel (TubeSolid).
Partial Friend NotInheritable Class CadWorkspace

    ''' <summary>Mudeli objekti juurde kuuluv toru.</summary>
    Friend NotInheritable Class TubeBody
        Public Property Tube As TubeItem
        Public Property Mesh As TubeMesh
    End Class

    Private Shared ReadOnly tubeBodies As New Runtime.CompilerServices.ConditionalWeakTable(Of IGeoObject, TubeBody)

    Friend Shared ReadOnly InsideColour As Color = Color.FromArgb(150, 166, 184)

    Friend Shared Function TubeOf(item As IGeoObject) As TubeBody
        Dim found As TubeBody = Nothing
        If item IsNot Nothing Then tubeBodies.TryGetValue(item, found)
        Return found
    End Function

    ''' <summary>Mudeli torud.</summary>
    Friend Function Tubes() As List(Of (Item As IGeoObject, Body As TubeBody))
        Dim result As New List(Of (Item As IGeoObject, Body As TubeBody))
        If cad Is Nothing Then Return result
        Dim model = DrawingModel
        For index = 0 To model.Count - 1
            Dim body = TubeOf(model(index))
            If body IsNot Nothing Then result.Add((model(index), body))
        Next
        Return result
    End Function

    ''' <summary>Toru mudeli objektiks: plokk nähtavate servadega. Teostamatu toru korral InvalidDataException põhjusega.</summary>
    Private Function MakeTube(tube As TubeItem) As IGeoObject
        Dim trouble = tube.Part.Problem()
        If trouble <> "" Then Throw New InvalidDataException(trouble)
        Dim body As New TubeBody With {.Tube = tube, .Mesh = New TubeMesh(tube.Part)}
        Dim block = CADability.GeoObject.Block.Construct()
        block.Name = "Toru"
        For Each row In body.Mesh.Lines
            Dim path = Polyline.Construct()
            path.SetPoints(row.Select(Function(p) Gp3(tube.Place(p))).ToArray(), False)
            block.Add(path)
        Next
        cad.CadFrame.Project.SetDefaults(block)
        tubeBodies.AddOrUpdate(block, body)
        Return block
    End Function

    ''' <summary>Paneb mudelisse uue toru või vahetab vana välja (üks tagasivõtmise samm). False: põhjus on juba käsureal öeldud.</summary>
    Private Function PlaceTube(tube As TubeItem, Optional instead As IGeoObject = Nothing) As Boolean
        If tube Is Nothing Then Return False
        If instead IsNot Nothing AndAlso Not StillInModel(instead) Then
            Say("Detail muutus vahepeal: alusta käsku uuesti.")
            Return False
        End If
        Try
            Dim made = MakeTube(tube)
            Dim picked = pickedHit.Found AndAlso instead IsNot Nothing AndAlso pickedHit.Item Is instead, old = pickedHit
            AsOneStep(Sub()
                          If instead IsNot Nothing Then DrawingModel.Remove(instead)
                          DrawingModel.Add(made)
                      End Sub)
            sceneHover = Nothing
            ClearGhost()
            If instead IsNot Nothing Then currentTube = made
            ' Valitud osa jääb valituks ka uuel torul.
            If picked Then
                scenePicked.Clear()
                pickedHit = Nothing
                Dim same = SceneOf(made).Pieces.FirstOrDefault(Function(piece) piece.Tube.Face = old.Piece.Tube.Face AndAlso piece.Tube.Index = old.Piece.Tube.Index)
                If same IsNot Nothing Then
                    pickedHit = New SceneHit With {.Found = True, .Item = made, .Piece = same, .Tube = TubeOf(made), .Place = old.Place}
                    scenePicked.AddRange(Siblings(same))
                End If
            End If
            FillTubePanel()
            RefreshMarks()
            RestartRunning()
            Return True
        Catch ex As InvalidDataException
            Say(ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Kas objekt on veel mudelis. Vahetatud detaili asemele uut pannes tekiks muidu teine detail esimese sisse.</summary>
    Private Function StillInModel(item As IGeoObject) As Boolean
        Dim model = DrawingModel
        For index = 0 To model.Count - 1
            If model(index) Is item Then Return True
        Next
        Return False
    End Function

    ''' <summary>Detaili muudeti paneelilt käsu ajal: käsk, mis mäletab vana detaili, algab otsast. Käsu enda muudatus seda ei tee.</summary>
    Private Sub RestartRunning()
        Dim steps = RunningSteps()
        If steps IsNot Nothing AndAlso Not steps.IsBusy Then ResumeSteps(steps)
    End Sub

    Friend Shared Function SceneOfTube(tube As TubeItem, mesh As TubeMesh) As SceneBody
        Dim result As New SceneBody
        Dim box = BoundingBox.Empty
        For Each patch In mesh.Patches
            Dim piece As New ScenePiece With {.Tube = patch, .Points = patch.Points.Select(Function(p) Gp3(tube.Place(p))).ToArray(), .Normals = patch.Normals.Select(Function(n) Gv3(tube.Direct(n))).ToArray(), .Triangles = patch.Triangles.ToArray(),
                .Colour = If(patch.Face = TubeFace.Outside, SkinColour, If(patch.Face = TubeFace.Inside, InsideColour, RimColour))}
            For Each p In piece.Points
                box.MinMax(p)
            Next
            result.Pieces.Add(piece)
        Next
        For Each row In mesh.Lines
            result.Lines.Add((row.Select(Function(p) Gp3(tube.Place(p))).ToArray(), False, Nothing))
        Next
        result.Box = box
        Return result
    End Function

    ' ---------- hiire all ----------

    ''' <summary>Toru välispind, kuhu ava läheb (nelikanttorul tasane külg, mitte nurk).</summary>
    Private Shared Function IsTubeSkin(hit As SceneHit) As Boolean
        If Not hit.Found OrElse hit.Tube Is Nothing OrElse hit.Piece.Tube.Face <> TubeFace.Outside Then Return False
        Return hit.Tube.Tube.Part.Shape = TubeShape.Round OrElse hit.Piece.Tube.Index Mod 2 = 1
    End Function

    Private Shared Function IsTubeAny(hit As SceneHit) As Boolean
        Return hit.Found AndAlso hit.Tube IsNot Nothing
    End Function

    Private Shared Function IsTubeHole(hit As SceneHit) As Boolean
        Return hit.Found AndAlso hit.Tube IsNot Nothing AndAlso hit.Piece.Tube.Face = TubeFace.Hole
    End Function

    Private Shared Function LocalOf(hit As SceneHit) As Double()
        Return hit.Tube.Tube.Local({hit.Place.x, hit.Place.y, hit.Place.z})
    End Function

    ''' <summary>Suund ümber toru, nagu see ekraanil on: 0° = üles, 90° = paremale (vaadates toru algusest lõpu poole), 180° = alla.</summary>
    Friend Shared Function ShownTurn(turn As Double) As Double
        Dim result = Math.Round((turn - 90) Mod 360, 6)
        Return If(result < 0, result + 360, result)
    End Function

    Friend Shared Function InnerTurn(shown As Double) As Double
        Dim result = (shown + 90) Mod 360
        Return If(result < 0, result + 360, result)
    End Function

    ''' <summary>Koht toru pinnal: X toru algusest, Y nelikanttorul nihe külje keskjoonest, ümartorul suund kraadides.</summary>
    Friend Function TubeSpot(hit As SceneHit) As DPoint
        Dim p = LocalOf(hit), part = hit.Tube.Tube.Part, near = PixelsToMm(7)
        Dim x = If(Math.Abs(p(0) - part.Length / 2) < near, part.Length / 2, Rounded(p(0)))
        If part.Shape = TubeShape.Round Then
            Dim turn = ShownTurn(Math.Atan2(p(2), p(1)) * 180 / Math.PI)
            Dim step_ = If(MousePace() > 5, 15.0, 5.0)
            Return New DPoint(x, Math.Round(turn / step_) * step_ Mod 360)
        End If
        Dim frame = TubeSection.DrillFrame(New TubeHole With {.Turn = SideTurn(hit)}, False)
        Dim y = p(1) * frame.WY + p(2) * frame.WZ
        Return New DPoint(x, If(Math.Abs(y) < near, 0, Rounded(y)))
    End Function

    ' Külje suund: nelikanttorul lähim täisnurk, ümartorul klõpsatud koht 15° kaupa.
    Private Shared Function SideTurn(hit As SceneHit) As Double
        Dim p = LocalOf(hit), part = hit.Tube.Tube.Part
        If part.Shape = TubeShape.Round Then Return (Math.Round(Math.Atan2(p(2), p(1)) * 180 / Math.PI / 15) * 15 + 360) Mod 360
        If hit.Piece.Tube.Face = TubeFace.Outside AndAlso hit.Piece.Tube.Index Mod 2 = 1 Then Return {90, 180, 270, 0}(hit.Piece.Tube.Index \ 2)
        ' Nurgal või otsas: külg, millele koht on kõige lähemal.
        Dim across = p(1) / (part.Width / 2), up = p(2) / (part.Height / 2)
        Return If(Math.Abs(across) > Math.Abs(up), If(across > 0, 0, 180), If(up > 0, 90, 270))
    End Function

    Private Shared Function AtFinish(hit As SceneHit) As Boolean
        If hit.Piece.Tube.Face = TubeFace.StartEnd Then Return False
        If hit.Piece.Tube.Face = TubeFace.FinishEnd Then Return True
        Return LocalOf(hit)(0) > hit.Tube.Tube.Part.Length / 2
    End Function

    ''' <summary>Ava, mille serva lähedal või mille sees hiir on; ees olev sein varjab.</summary>
    Private Function TubeHoleUnder(at As System.Drawing.Point) As SceneHit
        Dim best As SceneHit = Nothing
        If cad Is Nothing Then Return best
        Dim all = Tubes()
        If all.All(Function(one) one.Body.Mesh.Rims.Count = 0) Then Return best
        Dim projection = cad.CadFrame.ActiveView.Projection
        Dim ray = projection.PointBeam(at)
        Dim along = ray.Direction.Normalized
        If along * projection.Direction < 0 Then along = -along
        Dim from = ray.Location - 100000.0 * along
        Dim front = HitScene(at), reach = 7 * Math.Max(1.0, DeviceDpi / 96.0)
        For Each one In all
            Dim tube = one.Body.Tube
            For Each rim In one.Body.Mesh.Rims
                If Gv3(tube.Direct(rim.Outward)) * along > -0.02 Then Continue For
                Dim places = rim.Points.Select(Function(p) Gp3(tube.Place(p))).ToList()
                Dim seen = places.Select(Function(p)
                                             Dim q = projection.ProjectF(p)
                                             Return New DPoint(q.X, q.Y)
                                         End Function).ToList()
                Dim mouse As New DPoint(at.X, at.Y), inside = False, gap = Double.MaxValue
                For k = 0 To seen.Count - 2
                    Dim a = seen(k), b = seen(k + 1)
                    gap = Math.Min(gap, If(a.DistanceTo(b) < 0.000001, a.DistanceTo(mouse), DraftCurve.Line(a, b).Distance(mouse)))
                    If (a.Y > mouse.Y) <> (b.Y > mouse.Y) AndAlso mouse.X < (b.X - a.X) * (mouse.Y - a.Y) / (b.Y - a.Y) + a.X Then inside = Not inside
                Next
                If Not inside AndAlso gap > reach Then Continue For
                Dim centre As New GeoPoint(places.Average(Function(p) p.x), places.Average(Function(p) p.y), places.Average(Function(p) p.z))
                Dim depth = (centre - from) * along
                Dim slack = places.Max(Function(p) Math.Abs((p - centre) * along)) + tube.Part.Thickness
                If front.Found AndAlso front.Depth < depth - slack - PixelsToMm(reach) Then Continue For
                If best.Found AndAlso best.Depth < depth Then Continue For
                Dim number = rim.Hole
                Dim piece = SceneOf(one.Item).Pieces.First(Function(found) found.Tube.Face = TubeFace.Hole AndAlso found.Tube.Index = number)
                best = New SceneHit With {.Found = True, .Item = one.Item, .Piece = piece, .Depth = depth, .Place = centre, .Tube = one.Body}
            Next
        Next
        Return best
    End Function

    Private lastTube As SceneHit

    ''' <summary>Toru külg, mille kohal hiir viimati oli (sama toru uus kuju pärast muudatust).</summary>
    Private Function LastTubeSide() As SceneHit
        If Not lastTube.Found Then Return Nothing
        Dim item = If(SceneItems().Contains(lastTube.Item), lastTube.Item, currentTube)
        If item Is Nothing OrElse TubeOf(item) Is Nothing OrElse Not SceneItems().Contains(item) Then Return Nothing
        Dim side = lastTube.Piece.Tube.Index
        Dim piece = SceneOf(item).Pieces.FirstOrDefault(Function(found) found.Tube.Face = TubeFace.Outside AndAlso found.Tube.Index = side)
        If piece Is Nothing Then Return Nothing
        Return New SceneHit With {.Found = True, .Item = item, .Piece = piece, .Tube = TubeOf(item), .Place = lastTube.Place}
    End Function

    Private Function DescribeTube(hit As SceneHit) As String
        Dim say_ = Function(text As String) DxfSorter.UiText.Translate(text)
        Dim part = hit.Tube.Tube.Part
        Select Case hit.Piece.Tube.Face
            Case TubeFace.Hole
                Dim hole = part.Holes(hit.Piece.Tube.Index)
                Return say_("Toru ava") & " " & (hit.Piece.Tube.Index + 1).ToString(Globalization.CultureInfo.CurrentCulture) & ": " & SizeOfHole(hole) & "   X " & Mm(hole.X) & "   " & Mm(ShownTurn(hole.Turn)) & "°" & If(hole.Offset = 0, "", "   " & say_("nihe") & " " & Mm(hole.Offset)) &
                    If(hole.Through, "   " & say_("läbi mõlema seina"), "")
            Case TubeFace.StartEnd : Return say_("Algus") & ": " & DescribeCut(part.StartCut)
            Case TubeFace.FinishEnd : Return say_("Lõpp") & ": " & DescribeCut(part.EndCut)
        End Select
        Return say_("Toru") & ": " & part.Name & "   L " & Mm(part.Length) & " mm"
    End Function

    Friend Shared Function SizeOfHole(hole As TubeHole) As String
        Return If(hole.Kind = TubeHoleKind.Round, "Ø " & Mm(hole.Length), Mm(hole.Length) & " × " & Mm(hole.Width))
    End Function

    Private Shared Function DescribeCut(cut As TubeEnd) As String
        Select Case cut.Kind
            Case TubeEndKind.Miter : Return DxfSorter.UiText.Translate("kaldlõige") & " " & Mm(cut.Angle) & "°"
            Case TubeEndKind.Saddle : Return DxfSorter.UiText.Translate("sadul torule") & " Ø " & Mm(cut.MateDiameter) & "   " & Mm(cut.MateAngle) & "°"
        End Select
        Return DxfSorter.UiText.Translate("sirge")
    End Function

    ' ---------- lint ----------

    Private Sub BuildTubeTab()
        ribbon.AddTab("Toru", "3d")
        SelectGroup()
        ribbon.AddGroup("Toru")
        Act("Ümartoru", "Uus ümartoru: mõõt on paremal paneelil (näiteks 60,3×3), pikkus käsurealt või kahe klõpsuga põrandal.", "tuberound", Sub() StartTube(TubeShape.Round), True)
        Act("Nelikanttoru", "Uus nelikanttoru: mõõt on paremal paneelil (näiteks 60×40×3), pikkus käsurealt või kahe klõpsuga põrandal.", "tubebox", Sub() StartTube(TubeShape.Box), True)
        Step3("Pikkus", "Muuda toru pikkust: klõpsa toru otsa lähedal (või lohista sealt) ja anna nihe; pluss = pikemaks.", "tubelength", Function() StepsTubeLength())
        Step3("Nihuta toru", "Toru uude kohta: klõpsa toru ja siis uut alguse kohta põrandal, või sisesta nihe X Y Z.", "move", Function() StepsTubeMove(False))
        Step3("Kopeeri toru", "Sama toru uude kohta: klõpsa toru ja siis koopia alguse kohta põrandal, või sisesta nihe X Y Z.", "copy2", Function() StepsTubeMove(True))
        Step3("Pööra toru 90°", "Klõps torul pöörab seda algusest 90° ümber püsttelje; Ctrl + klõps tõstab toru püsti või paneb pikali.", "rotate2", Function() StepsTubeTurn())
        ribbon.AddGroup("Otsad")
        Step3("Kaldlõige", "Toru ots kaldu (geering): klõpsa toru küljele otsa lähedal – see külg jääb lühemaks. Arv muudab nurka.", "tubemiter", Function() StepsTubeCut(TubeEndKind.Miter), True)
        Step3("Sadul", "Toru ots istub vastu teist ümartoru: klõpsa toru küljele otsa lähedal. Kaks arvu: teise toru läbimõõt ja telgede nurk.", "tubesaddle", Function() StepsTubeCut(TubeEndKind.Saddle), True)
        Step3("Sirge ots", "Lõike asemel jälle täisnurga all ots: klõpsa toru otsa lähedal.", "tubestraight", Function() StepsTubeCut(TubeEndKind.Straight), True)
        ribbon.AddGroup("Avad")
        Step3("Ring-ava", "Ring-ava toru seina: klõpsa kohta või sisesta X,Y (X toru algusest; Y nelikanttorul nihe külje keskelt, ümartorul suund kraadides).", "tubehole", Function() StepsTubeHole(TubeHoleKind.Round), True)
        Step3("Nelinurkne ava", "Nelinurkne ava toru seina: klõpsa kohta või sisesta X,Y; kaks arvu (piki risti) muudavad suurust.", "tubesquare", Function() StepsTubeHole(TubeHoleKind.Square), True)
        Step3("Pikkava", "Pikkava toru seina: klõpsa kohta või sisesta X,Y; kaks arvu (piki risti) muudavad suurust.", "tubeslot", Function() StepsTubeHole(TubeHoleKind.Slot))
        Act("Läbi mõlema seina", "Uued avad lähevad läbi toru mõlema seina.", "tubethrough", Sub()
                                                                                                  tubeThrough = Not tubeThrough
                                                                                                  ribbon.Invalidate()
                                                                                              End Sub, isChecked:=Function() tubeThrough)
        Step3("Avade rida", "Korda ava piki toru ja ümber toru: klõpsa ava, siis arv ja samm ning soovi korral arv ja nurk.", "tuberow", Function() StepsTubeRow())
        Step3("Kustuta ava või lõige", "Klõpsa ava või toru otsa: ava kaob, lõigatud ots saab jälle sirgeks.", "erase", Function() StepsTubeErase())
        ribbon.AddGroup("Laotus")
        Act("Laotus joonisele", "Toru välispinna laotus 1 : 1 2D joonisena: prindi, keera ümber toru ja märgi lõikejoon ning avad.", "tubespread", Sub() TubeToDrawing(), True)
        ribbon.AddGroup("Mõõt")
        Step3("Mõõda", "Hiire all oleva serva pikkus, seina suurus või painde nurk; kaks klõpsu annavad nende vahe.", "measure", Function() StepsMeasure3D(), True)
        ribbon.AddGroup("Salvesta")
        Act("Salvesta STEP", "Salvesta mudel STEP-failina.", "savestep", Sub() SaveAs("stp"), True)
        ViewColumn3D()
    End Sub

    ' ---------- käsud ----------

    Private tubeThrough As Boolean
    Private miterAngle As Double = 45
    Private saddleSize As New DPoint(60.3, 90)
    Private tubeHoleSize As Double = 10
    Private tubeSquareSize As New DPoint(30, 20)
    Private tubeSlotSize As New DPoint(20, 10)

    Private Sub StartTube(shape As TubeShape)
        If nextTube.Shape <> shape Then nextTube = If(shape = TubeShape.Round, lastRound, lastBox).Copy()
        PickNothing()
        currentTube = Nothing
        FillTubePanel(True)
        StartSteps(If(shape = TubeShape.Round, "Ümartoru", "Nelikanttoru"), Function() StepsTube())
    End Sub

    ''' <summary>Uus toru: pikkus käsurealt (toru läheb X-telje sihis olemasolevate kõrvale) või algus ja lõpp põrandal.</summary>
    Private Iterator Function StepsTube() As IEnumerable(Of CadStep)
        Do
            Dim size = Function() nextTube.Name
            Dim lift = Function() nextTube.Height / 2
            Dim make = Function(length As Double) As TubePart
                           Dim part = nextTube.Copy()
                           part.Length = length
                           part.Holes.Clear()
                           part.StartCut = New TubeEnd
                           part.EndCut = New TubeEnd
                           Return part
                       End Function
            Dim along = Function(a As DPoint, b As DPoint) As TubeItem
                            Dim d = b - a
                            Return If(d.Size < 1, Nothing, New TubeItem(make(Math.Round(d.Size, 6)), {a.X, a.Y, lift()}, {d.X, d.Y, 0.0}))
                        End Function
            Dim first As New CadStep With {.Lead = size(), .Prompt = "Sisesta toru pikkus või klõpsa toru alguspunkti põrandal. Mõõt on paremal paneelil.", .WantsFloor = True, .WantsSpot = True, .FreeSpot = True, .WantsValue = True}
            Yield first
            Dim made As TubeItem
            If first.Gave = StepAnswer.Value Then
                If Not first.Number > 0 Then
                    Say("Pikkus peab olema nullist suurem.")
                    Continue Do
                End If
                ' Uus toru teiste kõrvale: vahe 50 mm.
                Dim side = 0.0
                If SceneItems().Count > 0 Then side = SceneBox().Ymin - 50 - nextTube.Width / 2
                made = New TubeItem(make(first.Number), {0.0, side, lift()})
            Else
                Dim start = first.Spot
                ' Hiirega 15° kaupa, et raam tuleks sirge; trükitud pikkus käib samas suunas.
                Dim last As New CadStep With {.Lead = size(), .Prompt = "Klõpsa toru lõpp-punkti või sisesta pikkus (suund hiire järgi).", .WantsFloor = True, .WantsSpot = True, .FreeSpot = True, .Base = start, .Holds = True,
                    .Straighten = Function(p)
                                      Dim d = p - start
                                      If d.Size < 0.001 Then Return p
                                      Return start + DPoint.Polar(Math.Round(d.Angle / (Math.PI / 12)) * Math.PI / 12, Rounded(d.Size))
                                  End Function,
                    .LiveTube = Function(action) along(start, action.Pointer), .Reading = Function(action) {Mm(action.Pointer.DistanceTo(start))}}
                Yield last
                made = along(start, last.Spot)
                If made Is Nothing Then
                    Say("Toru on liiga lühike.")
                    Continue Do
                End If
            End If
            Dim empty = SceneItems().Count = 0
            If PlaceTube(made) Then
                KeepShape(made.Part)
                currentTube = Tubes().Last().Item
                FillTubePanel(True)
                If empty Then FitScene()
                Return
            End If
        Loop
    End Function

    Private Function TubeAsk(prompt As String) As CadStep
        Return New CadStep With {.Prompt = prompt, .WantsPlace = AddressOf IsTubeAny, .Refusal = "Klõpsa toru.", .Reading = AddressOf TubeBrief}
    End Function

    ''' <summary>Kaldlõige, sadul või sirge ots: otsa ja külje annab klõpsatud koht; suurus jääb kehtima.</summary>
    Private Iterator Function StepsTubeCut(kind As TubeEndKind) As IEnumerable(Of CadStep)
        Do
            Dim make = Function(hit As SceneHit) As TubeItem
                           If Not hit.Found Then Return Nothing
                           Dim part = hit.Tube.Tube.Part.Copy(), turn = SideTurn(hit)
                           Dim cut As New TubeEnd With {.Kind = kind, .Turn = turn}
                           If kind = TubeEndKind.Miter Then cut.Angle = miterAngle
                           If kind = TubeEndKind.Saddle Then
                               cut.MateDiameter = saddleSize.X
                               cut.MateAngle = saddleSize.Y
                           End If
                           If AtFinish(hit) Then part.EndCut = cut Else part.StartCut = cut
                           Return hit.Tube.Tube.WithPart(part)
                       End Function
            Dim ask As New CadStep With {.Lead = If(kind = TubeEndKind.Miter, Mm(miterAngle) & "°", If(kind = TubeEndKind.Saddle, "Ø " & Mm(saddleSize.X) & "   " & Mm(saddleSize.Y) & "°", "")),
                .Prompt = {"Klõpsa toru otsa lähedal: see ots läheb sirgeks.", "Klõpsa toru küljele otsa lähedal: see külg jääb lühemaks. Uus arv muudab nurka (0 = täisnurk).",
                    "Klõpsa toru küljele otsa lähedal. Kaks arvu (60.3 90): teise toru läbimõõt ja telgede nurk; teine toru kaldub klõpsatud külje poole."}(CInt(kind)),
                .WantsPlace = AddressOf IsTubeAny, .WantsValue = kind <> TubeEndKind.Straight, .WantsSize = kind = TubeEndKind.Saddle, .Refusal = "Klõpsa toru otsa lähedal.",
                .LiveTube = Function(action) make(action.Under), .LiveMark = Function(patch) patch.Face = TubeFace.StartEnd OrElse patch.Face = TubeFace.FinishEnd,
                .Reading = Function(action) If(action.Under.Found, If(kind = TubeEndKind.Miter, {Mm(miterAngle) & "°"}, If(kind = TubeEndKind.Saddle, {"Ø " & Mm(saddleSize.X), Mm(saddleSize.Y) & "°"}, {"0°"})), Nothing)}
            Yield ask
            If ask.Gave = StepAnswer.Value Then
                Dim given = ask.Numbers.Select(Function(value) Math.Abs(value)).ToList()
                If kind = TubeEndKind.Miter Then
                    If given(0) > 80 Then Say("Kaldlõike nurk peab olema kuni 80°.") Else miterAngle = given(0)
                Else
                    Dim lean = If(given.Count > 1, given(1), saddleSize.Y)
                    If given(0) = 0 OrElse lean < 20 OrElse lean > 160 Then Say("Sadula nurk peab olema 20°…160°.") Else saddleSize = New DPoint(given(0), lean)
                End If
                Continue Do
            End If
            PlaceTube(make(ask.Target), ask.Target.Item)
        Loop
    End Function

    ''' <summary>Paremklõpsu menüüst: ring-ava kohe klõpsatud kohta viimati kasutatud läbimõõduga.</summary>
    Private Sub HoleHere(hit As SceneHit)
        If Not IsTubeSkin(hit) Then
            Say("Ava läheb toru küljele (nelikanttorul tasasele osale).")
            Return
        End If
        Dim part = hit.Tube.Tube.Part.Copy(), p = TubeSpot(hit)
        Dim hole As New TubeHole With {.Kind = TubeHoleKind.Round, .X = p.X, .Length = tubeHoleSize, .Width = tubeHoleSize, .Through = tubeThrough, .Turn = If(part.Shape = TubeShape.Round, InnerTurn(p.Y), SideTurn(hit)), .Offset = If(part.Shape = TubeShape.Round, 0, p.Y)}
        part.Holes.Add(hole)
        PlaceTube(hit.Tube.Tube.WithPart(part), hit.Item)
    End Sub

    ''' <summary>Ava toru seina: suurus jääb kehtima, iga klõps teeb ühe ava.</summary>
    Private Iterator Function StepsTubeHole(kind As TubeHoleKind) As IEnumerable(Of CadStep)
        Dim round = kind = TubeHoleKind.Round
        Do
            Dim size = If(round, New DPoint(tubeHoleSize, tubeHoleSize), If(kind = TubeHoleKind.Slot, tubeSlotSize, tubeSquareSize))
            Dim make = Function(hit As SceneHit, p As DPoint) As TubeItem
                           If Not IsTubeSkin(hit) Then Return Nothing
                           Dim part = hit.Tube.Tube.Part.Copy()
                           Dim hole As New TubeHole With {.Kind = kind, .X = p.X, .Length = size.X, .Width = size.Y, .Through = tubeThrough}
                           If part.Shape = TubeShape.Round Then hole.Turn = InnerTurn(p.Y) Else hole.Turn = SideTurn(hit) : hole.Offset = p.Y
                           part.Holes.Add(hole)
                           Return hit.Tube.Tube.WithPart(part)
                       End Function
            Dim ask As New CadStep With {.Lead = If(round, "Ø " & Mm(size.X), Mm(size.X) & " × " & Mm(size.Y)) & If(tubeThrough, " ⇅", ""),
                .Prompt = If(round, "Klõpsa ava kohta torul või sisesta X,Y. Uus arv muudab läbimõõtu.", "Klõpsa ava kohta torul või sisesta X,Y. Kaks arvu (30 20: piki ja risti toruga) muudavad suurust."),
                .WantsPlace = AddressOf IsTubeSkin, .WantsValue = True, .WantsSize = Not round, .Refusal = "Ava läheb toru küljele (nelikanttorul tasasele osale).",
                .LiveTube = Function(action) make(action.Under, action.Pointer), .LiveMark = Function(patch) patch.Face = TubeFace.Hole, .Reading = AddressOf TubeReading}
            Yield ask
            If ask.Gave = StepAnswer.Value Then
                Dim given = ask.Numbers.Select(Function(value) Math.Abs(value)).Where(Function(value) value > 0).ToList()
                If given.Count = 0 Then
                    Say("Suurus peab olema nullist suurem.")
                    Continue Do
                End If
                Dim wanted = New DPoint(given(0), If(given.Count > 1, given(1), If(kind = TubeHoleKind.Slot, size.Y, given(0))))
                If round Then tubeHoleSize = given(0) Else If kind = TubeHoleKind.Slot Then tubeSlotSize = wanted Else tubeSquareSize = wanted
                Continue Do
            End If
            PlaceTube(make(ask.Target, ask.Spot), ask.Target.Item)
        Loop
    End Function

    Private Function TubeReading(action As StepAction) As IList(Of String)
        If Not IsTubeSkin(action.Under) Then Return Nothing
        Dim part = action.Under.Tube.Tube.Part, p = action.Pointer
        Return {"X " & Mm(p.X) & " / " & Mm(part.Length - p.X), If(part.Shape = TubeShape.Round, Mm(p.Y) & "°", "Y " & Mm(p.Y))}
    End Function

    ' Hiire kõrval on ainult arvud (sealne kiri on joontest): toru mõõt ja pikkus, ava mõõt ja koht, lõike nurk.
    Private Function TubeBrief(action As StepAction) As IList(Of String)
        If Not IsTubeAny(action.Under) Then Return Nothing
        Dim part = action.Under.Tube.Tube.Part, patch = action.Under.Piece.Tube
        If patch.Face = TubeFace.Hole Then Return {SizeOfHole(part.Holes(patch.Index)), "X " & Mm(part.Holes(patch.Index).X)}
        Dim cut = If(patch.Face = TubeFace.StartEnd, part.StartCut, If(patch.Face = TubeFace.FinishEnd, part.EndCut, Nothing))
        If cut IsNot Nothing AndAlso cut.Kind <> TubeEndKind.Straight Then Return {If(cut.Kind = TubeEndKind.Miter, Mm(cut.Angle) & "°", "Ø " & Mm(cut.MateDiameter) & "  " & Mm(cut.MateAngle) & "°")}
        Return {part.Name.Replace("⌀", "Ø "), "L " & Mm(part.Length)}
    End Function

    Private Function PickTubeHole(prompt As String) As CadStep
        Return New CadStep With {.Prompt = prompt, .WantsHole = True, .WantsPlace = AddressOf IsTubeHole, .Refusal = "Klõpsa ava serva.", .Reading = AddressOf TubeBrief}
    End Function

    ''' <summary>Avade rida piki toru ja soovi korral ümber toru.</summary>
    Private Iterator Function StepsTubeRow() As IEnumerable(Of CadStep)
        Do
            Dim pick = PickTubeHole("Klõpsa ava, mida korrata.")
            Yield pick
            Dim hit = pick.Target
            scenePicked.Clear()
            scenePicked.Add(hit.Piece)
            Dim ask As New CadStep With {.Prompt = "Sisesta avade arv ja samm piki toru, soovi korral ka arv ja nurk ümber toru (näiteks 4 50 või 4 50 2 90; miinus = teisele poole).", .WantsValue = True, .WantsSeveral = True, .Holds = True}
            Yield ask
            scenePicked.Clear()
            If ask.Numbers.Count < 2 OrElse ask.Numbers(0) < 1 Then
                Say("Vaja on vähemalt avade arvu ja sammu, näiteks 4 50.")
                Continue Do
            End If
            Dim several = Function(at As Integer) CInt(Math.Min(200, Math.Max(1, Math.Round(ask.Numbers(at)))))
            Dim part = hit.Tube.Tube.Part.Copy(), source = part.Holes(hit.Piece.Tube.Index), missed = 0
            Dim around = If(ask.Numbers.Count > 2, several(2), 1), angle = If(ask.Numbers.Count > 3, ask.Numbers(3), 90)
            For k = 0 To several(0) - 1
                For n = 0 To around - 1
                    If k = 0 AndAlso n = 0 Then Continue For
                    Dim copy = source.Copy()
                    copy.X += k * ask.Numbers(1)
                    copy.Turn = ((copy.Turn + n * angle) Mod 360 + 360) Mod 360
                    part.Holes.Add(copy)
                    If part.Problem() <> "" Then
                        part.Holes.RemoveAt(part.Holes.Count - 1)
                        missed += 1
                    End If
                Next
            Next
            If PlaceTube(hit.Tube.Tube.WithPart(part), hit.Item) AndAlso missed > 0 Then Say(DxfSorter.UiText.Translate("Avasid, mis torule ei mahtunud:") & " " & missed.ToString(Globalization.CultureInfo.CurrentCulture) & ". " & DxfSorter.UiText.Translate("Need jäid tegemata."))
        Loop
    End Function

    Private Iterator Function StepsTubeErase() As IEnumerable(Of CadStep)
        Do
            Dim ask As New CadStep With {.Prompt = "Klõpsa ava või toru otsa, mis kustutada.", .WantsPlace = Function(hit) IsTubeAny(hit) AndAlso Lightened(hit) IsNot Nothing, .OrHole = True,
                .Refusal = "Klõpsa ava või lõigatud otsa. Terve toru kustutab Delete, kui see on valitud.", .Reading = AddressOf TubeBrief}
            Yield ask
            PlaceTube(Lightened(ask.Target), ask.Target.Item)
        Loop
    End Function

    ' Toru ilma klõpsatud avata või lõiketa; Nothing: siin ei ole midagi kustutada.
    Private Shared Function Lightened(hit As SceneHit) As TubeItem
        Dim part = hit.Tube.Tube.Part.Copy()
        Select Case hit.Piece.Tube.Face
            Case TubeFace.Hole : part.Holes.RemoveAt(hit.Piece.Tube.Index)
            Case TubeFace.StartEnd
                If part.StartCut.Kind = TubeEndKind.Straight Then Return Nothing
                part.StartCut = New TubeEnd
            Case TubeFace.FinishEnd
                If part.EndCut.Kind = TubeEndKind.Straight Then Return Nothing
                part.EndCut = New TubeEnd
            Case Else : Return Nothing
        End Select
        Return hit.Tube.Tube.WithPart(part)
    End Function

    ''' <summary>Pikemaks või lühemaks ühest otsast: teine ots ja avad jäävad paigale.</summary>
    Private Shared Function Lengthened(tube As TubeItem, atFinish As Boolean, change As Double) As TubeItem
        Dim part = tube.Part.Copy()
        part.Length = Math.Round(part.Length + change, 6)
        If atFinish Then Return tube.WithPart(part)
        For Each hole In part.Holes
            hole.X += change
        Next
        Return New TubeItem(part, tube.Place({-change, 0.0, 0.0}), tube.Axis, tube.Up)
    End Function

    Private Iterator Function StepsTubeLength() As IEnumerable(Of CadStep)
        Do
            Dim pick = TubeAsk("Klõpsa toru selle otsa lähedal, mida liigutada, või lohista seda.")
            pick.Grabs = True
            Yield pick
            Dim hit = pick.Target, tube = hit.Tube.Tube, last = AtFinish(hit)
            Dim origin = Gp3(tube.Place({If(last, tube.Part.Length, 0.0), 0.0, 0.0})), away = If(last, 1.0, -1.0) * Gv3(tube.Axis)
            Dim far As New CadStep With {.Prompt = "Vii hiir uude kohta ja klõpsa, või sisesta nihe (pluss = pikemaks, miinus = lühemaks).", .WantsValue = True, .Holds = True, .LiveFor = hit.Item,
                .Slider = Function(at) Rounded(AlongAxis(origin, away, at)), .LiveTube = Function(action) If(action.Slid = 0 OrElse tube.Part.Length + action.Slid < 1, Nothing, Lengthened(tube, last, action.Slid)),
                .LiveMark = Function(patch) patch.Face = If(last, TubeFace.FinishEnd, TubeFace.StartEnd), .Ruler = Function(action) {origin, origin + action.Slid * away},
                .Reading = Function(action) {If(action.Slid > 0, "+", "") & Mm(action.Slid), "L " & Mm(tube.Part.Length + action.Slid)}}
            Yield far
            If far.Number = 0 Then Continue Do
            If tube.Part.Length + far.Number < 1 Then Say("Toru on liiga lühike.") Else PlaceTube(Lengthened(tube, last, far.Number), hit.Item)
        Loop
    End Function

    Private Iterator Function StepsTubeMove(copies As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim pick = TubeAsk(If(copies, "Klõpsa toru, mida kopeerida.", "Klõpsa toru, mida nihutada."))
            Yield pick
            Dim hit = pick.Target, tube = hit.Tube.Tube
            Do
                Dim shifted = Function(p As DPoint) tube.Moved(p.X - tube.Origin(0), p.Y - tube.Origin(1), 0)
                Dim ask As New CadStep With {.Prompt = "Klõpsa toru alguse uut kohta põrandal või sisesta nihe X Y Z (näiteks 0 500 0).", .WantsFloor = True, .WantsSpot = True, .FreeSpot = True, .WantsValue = True, .WantsSeveral = True, .Holds = True,
                    .LiveFor = If(copies, Nothing, hit.Item), .LiveTube = Function(action) shifted(action.Pointer),
                    .Reading = Function(action) {"ΔX " & Mm(action.Pointer.X - tube.Origin(0)) & "   ΔY " & Mm(action.Pointer.Y - tube.Origin(1))}}
                Yield ask
                Dim made As TubeItem
                If ask.Gave = StepAnswer.Value Then
                    Dim n = ask.Numbers
                    made = tube.Moved(n(0), If(n.Count > 1, n(1), 0), If(n.Count > 2, n(2), 0))
                Else
                    made = shifted(ask.Spot)
                End If
                If Not PlaceTube(made, If(copies, Nothing, hit.Item)) OrElse Not copies Then Exit Do
            Loop
        Loop
    End Function

    Private copiedTube As TubeItem
    Private copiedPlain As Boolean

    ''' <summary>Ctrl+C, X, V ja A mudelis, kus on toru või lehtdetail. CADability teeks neist ainult jooned (kirjeldus läheks kaotsi), seega
    ''' torul tehakse need siin ja muul juhul öeldakse, mida teha. False: tavaline mudel või valitud tavaline keha, käsu teeb CADability.</summary>
    Private Function ShortcutOnBodies(shortcut As String) As Boolean
        If draftStyle Then Return False
        Dim taking = shortcut = "Edit.Copy" OrElse shortcut = "Edit.Cut", ours = Tubes().Count + Sheets().Count > 0
        If taking AndAlso Not pickedHit.Found AndAlso (Not ours OrElse SelectedObjects().Count > 0) Then
            ' CADability valik (kast, joon): edasi kleebitakse seda, mitte varem kopeeritud toru.
            copiedTube = Nothing
            copiedPlain = SelectedObjects().Count > 0
            Return False
        End If
        If shortcut = "Edit.Paste" AndAlso copiedTube Is Nothing AndAlso Not ours Then Return False
        If shortcut = "Edit.Paste" AndAlso copiedPlain Then Return False
        If shortcut = "Edit.SelectAll" AndAlso Not ours Then Return False
        StopCommand()
        Select Case shortcut
            Case "Edit.Copy", "Edit.Cut"
                Dim hit = pickedHit
                If shortcut = "Edit.Cut" AndAlso IsTubeHole(hit) Then
                    Say("Valitud on toru ava: selle eemaldab Delete.")
                    Return True
                End If
                copiedTube = If(hit.Found, hit.Tube?.Tube, If(shortcut = "Edit.Copy" AndAlso currentTube IsNot Nothing AndAlso StillInModel(currentTube), CurrentTubeBody()?.Tube, Nothing))
                copiedPlain = False
                If copiedTube Is Nothing Then
                    Say(If(hit.Found, "Lehtdetaili siin ei kopeerita: tee sellest enne keha (Leht kehaks).", "Klõpsa enne toru, mida kopeerida."))
                    Return True
                End If
                If shortcut = "Edit.Cut" Then
                    PickNothing()
                    AsOneStep(Sub() DrawingModel.Remove(hit.Item))
                    FollowTube()
                    RefreshMarks()
                End If
                Report(DxfSorter.UiText.Translate("Toru on kopeeritud: Ctrl+V paneb selle teiste kõrvale."))
            Case "Edit.Paste"
                If copiedTube Is Nothing Then
                    Say("Kopeeri enne toru: klõps torul ja Ctrl+C.")
                    Return True
                End If
                ' Koopia teiste kõrvale, vahe 50 mm.
                Dim move = 0.0
                If SceneItems().Count > 0 Then move = SceneBox().Ymin - 50 - SceneOfTube(copiedTube, New TubeMesh(copiedTube.Part)).Box.Ymax
                If Not PlaceTube(copiedTube.Moved(0, move, 0)) Then Return True
                PickNothing()
                currentTube = Tubes().Last().Item
                FillTubePanel(True)
                ShowRightPanel()
                FitScene()
                RefreshMarks()
            Case Else : Say("Vali detail klõpsuga: ühe toru või lehe andmed on siis paneelil.")
        End Select
        Return True
    End Function

    Private Iterator Function StepsTubeTurn() As IEnumerable(Of CadStep)
        Do
            Dim pick = TubeAsk("Klõpsa toru: see pöördub algusest 90° ümber püsttelje. Ctrl + klõps: püsti või pikali.")
            Yield pick
            Dim tube = pick.Target.Tube.Tube
            If (Control.ModifierKeys And Keys.Control) <> 0 Then
                If Math.Abs(tube.Axis(2)) > 0.9 Then
                    PlaceTube(New TubeItem(tube.Part, {tube.Origin(0), tube.Origin(1), tube.Part.Height / 2}, {1.0, 0.0, 0.0}), pick.Target.Item)
                Else
                    PlaceTube(New TubeItem(tube.Part, {tube.Origin(0), tube.Origin(1), 0.0}, {0.0, 0.0, 1.0}, {-tube.Axis(0), -tube.Axis(1), 0.0}), pick.Target.Item)
                End If
            Else
                Dim turned = Function(v As Double()) New Double() {-v(1), v(0), v(2)}
                PlaceTube(New TubeItem(tube.Part, tube.Origin, turned(tube.Axis), turned(tube.Up)), pick.Target.Item)
            End If
        Loop
    End Function

    ''' <summary>Delete või menüü: valitud ava või lõige; toru pinna valikul terve toru (enne küsitakse).</summary>
    Private Sub RemovePickedTube()
        Dim hit = pickedHit
        Dim made = Lightened(hit)
        If made IsNot Nothing Then
            PickNothing()
            PlaceTube(made, hit.Item)
        ElseIf UiMessage.Show(Me, "Kas kustutan terve toru?", "Joonestus", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
            PickNothing()
            AsOneStep(Sub() DrawingModel.Remove(hit.Item))
            FillTubePanel()
        End If
        RefreshMarks()
    End Sub

    ' ---------- failid ----------

    ''' <summary>Toru tavalise kehana (teiste kehadega koos salvestamisel ja üldiste kehakäskude jaoks).</summary>
    Private Shared Function SolidOf(tube As TubeItem) As Solid
        Dim source = TempFile("toru-" & Guid.NewGuid().ToString("N") & ".step")
        Try
            TubeSolid.WriteAll({tube}, source)
            Dim model = Project.ReadFromFile(source, "stp")?.GetActiveModel()
            If model Is Nothing Then Return Nothing
            For index = 0 To model.Count - 1
                Dim found = TryCast(model(index), Solid)
                If found Is Nothing Then Continue For
                model.Remove(found)
                Return found
            Next
            Return Nothing
        Finally
            Try
                File.Delete(source)
            Catch ex As IOException
            End Try
        End Try
    End Function

    ''' <summary>Ainus või valitud toru; Nothing: põhjus on kasutajale öeldud.</summary>
    Private Function OneTube() As TubeBody
        Dim found = Tubes()
        If found.Count = 1 Then Return found(0).Body
        If currentTube IsNot Nothing AndAlso found.Any(Function(one) one.Item Is currentTube) Then Return TubeOf(currentTube)
        UiMessage.Show(Me, If(found.Count = 0, "Mudelis ei ole toru.", "Mudelis on mitu toru: klõpsa enne see toru, mille laotust vajad."), "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Return Nothing
    End Function

    ''' <summary>Välispinna laotus 2D joonisena.</summary>
    Private Sub TubeToDrawing()
        Dim body = OneTube()
        If body Is Nothing Then Return
        Try
            Dim target = TempFile(If(openedName = "", "toru", openedName) & "_laotus.dxf")
            Dim spread As New TubeSpread(body.Tube.Part)
            spread.ToDxf().Save(target)
            RaiseEvent OpenFlat(target)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 3D: toru laotus joonisele", ex)
        End Try
    End Sub

    ''' <summary>Lehemeistri enda toru-STEP avaneb muudetavate torudena; muu fail: False.</summary>
    Private Function OpenAsTubes(fileName As String) As Boolean
        Dim found As List(Of TubeItem) = Nothing
        Try
            found = TubeSolid.Read(fileName)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus 3D: toru kirjeldust ei loetud", ex.Message, fileName)
        End Try
        If found Is Nothing OrElse found.Any(Function(tube) tube.Part.Problem() <> "") Then Return False
        cad.CadFrame.Project = CADability.Project.CreateSimpleProject()
        openedName = IO.Path.GetFileNameWithoutExtension(fileName)
        ShowStyle(False)
        For Each tube In found
            DrawingModel.Add(MakeTube(tube))
        Next
        currentTube = Tubes()(0).Item
        KeepShape(found(0).Part)
        ribbon.Open("Toru")
        FillTubePanel(True)
        SeeHome()
        statusLabel.Text = DxfSorter.UiText.Translate("Avatud toruna:") & " " & IO.Path.GetFileName(fileName)
        Diagnostics.EventInfo("Joonestus 2D/3D: fail avatud", "toru", fileName)
        Return True
    End Function
End Class
