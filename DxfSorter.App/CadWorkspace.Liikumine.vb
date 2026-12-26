Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Bending
Imports DxfSorter.Drafting

' 1.40.0 (Jüri 25.12.2026: "3D osa pead korralikult üle vaatama, liigutused, funktsioonid jne"): liikumine 3D vaates nagu tema 3D CAD-is.
' Keskmine nupp all: pööramine ümber detaili keskme (Z-telg jääb püsti). Ctrl + keskmine nupp: nihutamine. Shift + keskmine nupp või
' parem nupp üles ja alla: suum. Rullik suumib hiire kohalt. Ilma käsuta: hiire all olev pind või serv on kollane, klõps valib (oranž)
' ja paremal paneelil on selle andmed; servast lohistades kasvab uus sein.
Partial Friend NotInheritable Class CadWorkspace

    Private Enum Motion
        Rest
        Spin
        Pan
        Zoom
    End Enum

    Private motionNow As Motion
    Private motionLast As System.Drawing.Point
    Private motionStart As System.Drawing.Point
    Private motionCentre As GeoPoint
    Private motionMoved As Boolean

    Private Function CanvasPlace(ByRef m As Message, ByRef canvas As Control) As Boolean
        canvas = TryCast(cad?.CadCanvas, Control)
        Return canvas IsNot Nothing AndAlso canvas.IsHandleCreated AndAlso m.HWnd = canvas.Handle
    End Function

    ''' <summary>Pööramine, nihutamine ja suumimine 3D vaates.</summary>
    Private Function SpaceGesture(ByRef m As Message) As Boolean
        If cad Is Nothing OrElse draftStyle Then Return False
        If m.Msg <> RightDownMessage AndAlso m.Msg <> RightUpMessage AndAlso m.Msg <> MiddleDownMessage AndAlso m.Msg <> MiddleUpMessage AndAlso
            Not (m.Msg = MouseMoveMessage AndAlso motionNow <> Motion.Rest) Then Return False
        Try
            Dim canvas As Control = Nothing
            If Not CanvasPlace(m, canvas) Then Return False
            Dim view = TryCast(cad.CadFrame.ActiveView, ModelView)
            If view Is Nothing Then Return False
            Dim at = MessagePlace(m), ratio = Math.Max(1.0, DeviceDpi / 96.0)
            Select Case m.Msg
                Case MiddleDownMessage, RightDownMessage
                    Dim held = Control.ModifierKeys
                    motionNow = If(m.Msg = RightDownMessage OrElse (held And Keys.Shift) <> 0, Motion.Zoom, If((held And Keys.Control) <> 0, Motion.Pan, Motion.Spin))
                    motionLast = at
                    motionStart = at
                    motionMoved = False
                    motionCentre = SpinCentre()
                    canvas.Focus()
                Case MouseMoveMessage
                    Dim keys_ = m.WParam.ToInt64()
                    If (keys_ And &H12L) = 0 Then
                        motionNow = Motion.Rest
                        Return False
                    End If
                    If Not motionMoved AndAlso Math.Abs(at.X - motionStart.X) + Math.Abs(at.Y - motionStart.Y) < 4 * ratio Then Return True
                    motionMoved = True
                    Dim dx = at.X - motionLast.X, dy = at.Y - motionLast.Y
                    motionLast = at
                    Select Case motionNow
                        Case Motion.Spin : SpinView(view, dx * 0.45 / ratio, dy * 0.45 / ratio)
                        Case Motion.Pan : PanView(view, dx, dy)
                        Case Motion.Zoom : ZoomAt(motionStart, Math.Exp(dy * 0.006 / ratio), False)
                    End Select
                Case MiddleUpMessage, RightUpMessage
                    Dim was = motionNow
                    motionNow = Motion.Rest
                    If Not motionMoved AndAlso m.Msg = RightUpMessage AndAlso was = Motion.Zoom Then ShowSpaceMenu(canvas, at)
                    If motionMoved Then
                        view.ForceInvalidateAll()
                        RefreshMarks()
                    End If
            End Select
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            motionNow = Motion.Rest
            Return False
        End Try
    End Function

    ''' <summary>Pööramise keskpunkt: detaili keskpaik.</summary>
    Private Function SpinCentre() As GeoPoint
        Dim box = SceneBox()
        Return New GeoPoint((box.Xmin + box.Xmax) / 2, (box.Ymin + box.Ymax) / 2, (box.Zmin + box.Zmax) / 2)
    End Function

    Private Sub PanView(view As ModelView, dx As Double, dy As Double)
        Dim seen = view.GetVisibleBoundingRect()
        Dim step_ = view.Projection.DeviceToWorldFactor
        view.ZoomToRect(New BoundingRect(seen.Left - dx * step_, seen.Bottom + dy * step_, seen.Right - dx * step_, seen.Top + dy * step_))
    End Sub

    ' Pöördlaud: külgsuunas ümber Z-telje, üles-alla ümber ekraani rõhtsa telje, kuni pealt- või altvaateni.
    Private Sub SpinView(view As ModelView, across As Double, up As Double)
        Dim project = view.Projection.UnscaledProjection
        Dim flat = view.Projection.InverseProjection * GeoVector.XAxis
        Dim turned = project * ModOp.Rotate(GeoVector.ZAxis, SweepAngle.Deg(If((project * GeoVector.ZAxis).y < -0.0001, -across, across)))
        Dim level = ModOp.Rotate(GeoVector.ZAxis, SweepAngle.Deg(-across)) * flat
        Dim tilted = turned * ModOp.Rotate(level, SweepAngle.Deg(up))
        ' Üle pea ei pöörata: Z-telg jääb ekraanil ülespoole.
        If (tilted * GeoVector.ZAxis).y < 0 Then tilted = turned
        view.SetViewDirection(tilted, motionCentre, True)
    End Sub

    ''' <summary>Vaade valitud suunast, kogu detail aknas.</summary>
    Private Sub SeeFrom(toward As GeoVector, up As GeoVector, Optional fit As Boolean = True)
        If Not EnsureStarted() Then Return
        LookFrom(toward, up)
        If fit Then FitScene()
        RefreshMarks()
    End Sub

    ''' <summary>Mahutab detaili aknasse (serva ümber jääb ruumi).</summary>
    Private Sub FitScene()
        Dim view = TryCast(cad.CadFrame.ActiveView, ModelView)
        If view Is Nothing Then Return
        Dim box = SceneBox()
        Dim seen = BoundingRect.EmptyBoundingRect
        For Each x In {box.Xmin, box.Xmax}
            For Each y In {box.Ymin, box.Ymax}
                For Each z In {box.Zmin, box.Zmax}
                    seen.MinMax(view.Projection.ProjectUnscaled(New GeoPoint(x, y, z)))
                Next
            Next
        Next
        Dim room = Math.Max(5, 0.12 * Math.Max(seen.Width, seen.Height))
        seen.Inflate(room, room)
        view.ZoomToRect(AbovePill(seen))
        view.ForceInvalidateAll()
    End Sub

    Private Sub SeeHome()
        SeeFrom(New GeoVector(-1, 1.2, -0.9), GeoVector.ZAxis)
    End Sub

    ''' <summary>Otsevaade valitud pinnale (selle puudumisel põhiplaadile).</summary>
    Private Sub SeePlan()
        Dim piece = scenePicked.FirstOrDefault(Function(one) one.Normals.Length > 0)
        If piece Is Nothing Then
            SeeFrom(-GeoVector.ZAxis, GeoVector.YAxis)
            Return
        End If
        Dim n = piece.Normals(0).Normalized
        If n * cad.CadFrame.ActiveView.Projection.Direction > 0 Then n = -n
        SeeFrom(-n, If(Math.Abs(n.z) > 0.9, GeoVector.YAxis, GeoVector.ZAxis), False)
        FitScene()
    End Sub

    ' ---------- valimine ilma käsuta ----------

    Private pressPlace As System.Drawing.Point?
    Private pressHit As SceneHit

    ''' <summary>Hiir 3D vaates, kui käsku ei ole: esiletõst, valik ja servast lohistamine. True: CADability seda teadet ei näe.</summary>
    Private Function ScenePointer(ByRef m As Message) As Boolean
        If cad Is Nothing OrElse draftStyle Then Return False
        If m.Msg <> MouseMoveMessage AndAlso m.Msg <> LeftDownMessage AndAlso m.Msg <> LeftUpMessage Then Return False
        Try
            Dim canvas As Control = Nothing
            If Not CanvasPlace(m, canvas) Then Return False
            Dim current = cad.CadFrame.ActiveAction
            If Not (current Is Nothing OrElse TypeOf current Is CADability.Actions.SelectObjectsAction) Then
                If sceneHover IsNot Nothing AndAlso Not TypeOf current Is StepAction Then
                    sceneHover = Nothing
                    RefreshMarks()
                End If
                pressPlace = Nothing
                Return False
            End If
            Dim at = MessagePlace(m)
            Select Case m.Msg
                Case MouseMoveMessage
                    If pressPlace.HasValue Then
                        If (m.WParam.ToInt64() And 1L) = 0 Then
                            pressPlace = Nothing
                        ElseIf Math.Abs(at.X - pressPlace.Value.X) + Math.Abs(at.Y - pressPlace.Value.Y) > 10 AndAlso (IsFreeRim(pressHit) OrElse IsHole(pressHit)) Then
                            Dim given = pressHit
                            Dim from = pressPlace.Value
                            pressPlace = Nothing
                            PickNothing()
                            If IsHole(given) Then StartSteps("Nihuta ava", Function() StepsMoveHole(given)) Else StartSteps("Sein", Function() StepsWall(given))
                            RunningSteps()?.Grab(from)
                            Return True
                        End If
                        Return pressPlace.HasValue
                    End If
                    Dim hit = PlainHit(at)
                    If hit.Piece IsNot sceneHover Then
                        sceneHover = hit.Piece
                        RefreshMarks()
                    End If
                    If hit.Found Then ShowSpot(hit)
                    Return hit.Found AndAlso (hit.Sheet IsNot Nothing OrElse hit.Tube IsNot Nothing)
                Case LeftDownMessage
                    pressHit = PlainHit(at)
                    If Not pressHit.Found OrElse (pressHit.Sheet Is Nothing AndAlso pressHit.Tube Is Nothing) Then
                        PickNothing()
                        Return False
                    End If
                    pressPlace = at
                    canvas.Focus()
                    Return True
                Case LeftUpMessage
                    If Not pressPlace.HasValue Then Return False
                    pressPlace = Nothing
                    PickPiece(pressHit, (Control.ModifierKeys And Keys.Control) <> 0)
                    Return True
            End Select
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            pressPlace = Nothing
        End Try
        Return False
    End Function

    ' Ilma käsuta: ava serva lähedal ava, muidu see, mis hiire all on.
    Private Function PlainHit(at As System.Drawing.Point) As SceneHit
        Dim hole = HoleUnder(at, False)
        If Not hole.Found Then hole = TubeHoleUnder(at)
        Return If(hole.Found, hole, HitScene(at, Nothing, True))
    End Function

    Private Sub ShowSpot(hit As SceneHit)
        Dim culture = Globalization.CultureInfo.InvariantCulture
        coordLabel.Text = "X:  " & hit.Place.x.ToString("0.0", culture) & "   Y:  " & hit.Place.y.ToString("0.0", culture) & "   Z:  " & hit.Place.z.ToString("0.0", culture) & "   mm"
    End Sub

    Private Sub PickPiece(hit As SceneHit, more As Boolean)
        If Not more Then scenePicked.Clear()
        For Each piece In Siblings(hit.Piece).ToList()
            If scenePicked.Contains(piece) Then scenePicked.Remove(piece) Else scenePicked.Add(piece)
        Next
        pickedHit = If(scenePicked.Count = 0, Nothing, hit)
        If pickedHit.Tube IsNot Nothing Then currentTube = pickedHit.Item
        Report(If(pickedHit.Found, If(hit.Tube Is Nothing, DescribePiece(hit), DescribeTube(hit)), ""))
        FillSheetPanel()
        ShowRightPanel()
        RefreshMarks()
    End Sub

    Private pickedHit As SceneHit

    Private Sub PickNothing()
        If scenePicked.Count = 0 AndAlso Not pickedHit.Found Then Return
        scenePicked.Clear()
        pickedHit = Nothing
        Report("")
        FillSheetPanel()
        RefreshMarks()
    End Sub

    ''' <summary>Seina number (0 = põhiplaat), mille pinnale või paindele hiir näitab; -1: ei ole lehtdetail.</summary>
    Private Shared Function WallOf(hit As SceneHit) As Integer
        If Not hit.Found OrElse hit.Sheet Is Nothing Then Return -1
        Dim patch = hit.Piece.Patch
        If patch.BendIndex >= 0 Then
            Dim owners = hit.Sheet.Part.Flatten().Owners
            Return If(patch.BendIndex < owners.Count, owners(patch.BendIndex), 0)
        End If
        If patch.Side IsNot Nothing AndAlso patch.LoopIndex = 0 Then
            Dim a As New DPoint(patch.Side.AX, patch.Side.AY), b As New DPoint(patch.Side.BX, patch.Side.BY)
            Return hit.Sheet.Part.OwnerAt(0.5 * (a + b) + 0.01 * (b - a).Unit().Left())
        End If
        Return hit.Sheet.Part.OwnerAt(hit.Flat)
    End Function

    ''' <summary>Vaba sirge serv (mitte ava, mitte painde külg): sinna saab seina panna ja seda saab tõmmata.</summary>
    Private Shared Function IsFreeRim(hit As SceneHit) As Boolean
        Return hit.Found AndAlso hit.Sheet IsNot Nothing AndAlso hit.Piece.Patch.Side IsNot Nothing AndAlso hit.Piece.Patch.LoopIndex = 0
    End Function

    Private Shared Function IsWallFace(hit As SceneHit) As Boolean
        Return hit.Found AndAlso hit.Sheet IsNot Nothing AndAlso Not hit.Piece.Patch.Rim AndAlso hit.Piece.Patch.WallIndex >= 0
    End Function

    Private Function DescribePiece(hit As SceneHit) As String
        Dim say_ = Function(text As String) DxfSorter.UiText.Translate(text)
        Dim patch = hit.Piece.Patch
        If patch Is Nothing Then Return ""
        If patch.BendIndex >= 0 Then
            Dim bend = hit.Sheet.Shown.Bends(patch.BendIndex)
            Return say_("Paine") & ": " & bend.Angle.ToString("0.##", Globalization.CultureInfo.CurrentCulture) & "°   R " & Mm(bend.InnerRadius) & "   " & say_(If(bend.Up, "üles", "alla"))
        End If
        If IsHole(hit) Then
            Dim index = 0, room_ As SheetPart.WallRoom = Nothing
            Dim hole = HoleOf(hit, index, room_)
            If hole Is Nothing Then Return ""
            Dim d = hole.Center - room_.Corner
            Return say_("Ava") & ": " & If(hole.Kind = SheetPart.HoleKind.Round, "Ø " & Mm(hole.Wide), Mm(hole.Wide) & " × " & Mm(hole.Deep)) & "   X " & Mm(d.Dot(room_.U)) & "   Y " & Mm(d.Dot(room_.N))
        End If
        If patch.Side IsNot Nothing Then
            Return say_("Serv") & ": " & Mm(New DPoint(patch.Side.AX, patch.Side.AY).DistanceTo(New DPoint(patch.Side.BX, patch.Side.BY))) & " mm"
        End If
        Dim loops = hit.Sheet.Shown.Walls(patch.WallIndex).Loops
        If patch.Rim Then Return ""
        Dim room = RoomOf(hit)
        Return say_("Sein") & ": " & Mm(room.Wide) & " × " & Mm(room.Deep) & " mm   " & say_("avasid") & " " & (loops.Count - 1).ToString(Globalization.CultureInfo.CurrentCulture)
    End Function

    ' ---------- paremklõpsu menüü ----------

    Private Sub ShowSpaceMenu(canvas As Control, at As System.Drawing.Point)
        Dim menu As New ContextMenuStrip With {.Font = promptFont}
        Dim add = Sub(text As String, run As System.Action) menu.Items.Add(DxfSorter.UiText.Translate(text), Nothing, Sub() run())
        If RunningSteps() IsNot Nothing Then
            add("Lõpeta käsk (Esc)", Sub() StopCommand())
            menu.Items.Add(New ToolStripSeparator())
        Else
            Dim hit = PlainHit(at)
            If hit.Found AndAlso hit.Tube IsNot Nothing Then
                PickPiece(hit, False)
                If IsTubeHole(hit) Then add("Kustuta ava", Sub() RemovePickedTube())
                If Lightened(hit) IsNot Nothing AndAlso Not IsTubeHole(hit) Then add("Tee ots sirgeks", Sub() RemovePickedTube())
                If IsTubeSkin(hit) Then add("Ring-ava siia", Sub() HoleHere(hit))
                add("Kaldlõige", Sub() StartSteps("Kaldlõige", Function() StepsTubeCut(TubeEndKind.Miter)))
                add("Laotus joonisele", Sub() TubeToDrawing())
                menu.Items.Add(New ToolStripSeparator())
            ElseIf hit.Found AndAlso hit.Sheet IsNot Nothing Then
                PickPiece(hit, False)
                If IsHole(hit) Then add("Nihuta ava", Sub() StartSteps("Nihuta ava", Function() StepsMoveHole(hit)))
                If IsFreeRim(hit) Then
                    add("Lisa sein sellele servale", Sub() StartSteps("Sein", Function() StepsWall(hit)))
                    add("Tõmba seda serva", Sub() StartSteps("Tõmba serva", Function() StepsPull(hit)))
                End If
                If WallOf(hit) > 0 OrElse hit.Piece.Patch.LoopIndex > 0 Then add("Kustuta", Sub() RemovePicked())
                If IsWallFace(hit) Then
                    add("Ring-ava siia", Sub() StartSteps("Ring-ava", Function() StepsHole(SheetPart.HoleKind.Round)))
                    add("Otsevaade sellele pinnale", Sub() SeePlan())
                End If
                menu.Items.Add(New ToolStripSeparator())
            End If
        End If
        add("Kogu detail aknasse", Sub()
                                       FitScene()
                                       RefreshMarks()
                                   End Sub)
        add("Algvaade", Sub() SeeHome())
        AddHandler menu.Closed, Sub() BeginInvoke(New System.Action(Sub() menu.Dispose()))
        menu.Show(canvas, at)
    End Sub
End Class
