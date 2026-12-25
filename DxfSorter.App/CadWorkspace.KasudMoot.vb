Imports System.Collections.Generic
Imports System.Linq
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Drafting

' 1.37.0: mõõtmine (tulemus käsurea all, joonisele ei lisata midagi), mõõtude lisamine joonisele, suum ja vaated.
Partial Friend NotInheritable Class CadWorkspace

    ' ---------- mõõda ----------

    Private Shared Function Degrees(radians As Double) As String
        Dim value = radians * 180 / Math.PI
        If value < 0 Then value += 360
        Return value.ToString("0.###", Globalization.CultureInfo.CurrentCulture) & "°"
    End Function

    ''' <summary>Kahe punkti vahe: "" kaugus koos ΔX ja ΔY-ga, "X" ainult horisontaalne, "Y" ainult vertikaalne.</summary>
    Private Iterator Function StepsMeasure(axis As String) As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Klõpsa esimest punkti.")
            Yield first
            Dim a = first.Spot
            Dim ending = Function(p As DPoint) If(axis = "X", New DPoint(p.X, a.Y), If(axis = "Y", New DPoint(a.X, p.Y), p))
            Dim second = AskSpot("Klõpsa teist punkti.", a, Function(p) Ghosts(DraftCurve.Line(a, ending(p))))
            Yield second
            Dim d = second.Spot - a
            Select Case axis
                Case "X" : Report("ΔX = " & Mm(Math.Abs(d.X)) & " mm")
                Case "Y" : Report("ΔY = " & Mm(Math.Abs(d.Y)) & " mm")
                Case Else : Report(DistanceText(Gp(a), Gp(second.Spot)))
            End Select
        Loop
    End Function

    Private Iterator Function StepsMeasurePoint() As IEnumerable(Of CadStep)
        Do
            Dim ask = AskSpot("Klõpsa punkti, mille koordinaate vajad.")
            Yield ask
            Report("X = " & Mm(ask.Spot.X) & "   Y = " & Mm(ask.Spot.Y) & " mm")
        Loop
    End Function

    Private Iterator Function StepsMeasureCircle() As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Klõpsa ringi või kaart.", AddressOf IsRound, "Siin ei ole kaart ega ringi.")
            Yield pick
            Dim round = pick.Hit.Curve
            Report("R = " & Mm(round.Radius) & "   Ø = " & Mm(2 * round.Radius) & "   " & DxfSorter.UiText.Translate("keskpunkt") & " X = " & Mm(round.Center.X) & "  Y = " & Mm(round.Center.Y) &
                If(round.IsCircle, "", "   " & DxfSorter.UiText.Translate("pikkus") & " " & Mm(round.Length) & "   " & DxfSorter.UiText.Translate("nurk") & " " & Degrees(Math.Abs(round.Sweep))))
        Loop
    End Function

    Private Iterator Function StepsMeasureAngle() As IEnumerable(Of CadStep)
        Do
            Dim first = AskItem("Vali esimene sirge.", AddressOf IsStraight, "Siin ei ole sirget.")
            Yield first
            Dim second = AskItem("Vali teine sirge.", Function(found) IsStraight(found) AndAlso Not found.Same(first.Hit), "Siin ei ole teist sirget.")
            second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
            Yield second
            Dim u = first.Hit.Curve.Heading(0), v = second.Hit.Curve.Heading(0)
            Dim crossing = DraftGeometry.SupportCrossings(first.Hit.Curve, second.Hit.Curve)
            If crossing.Count = 0 Then
                Dim gap = Math.Abs((second.Hit.Curve.A - first.Hit.Curve.A).Dot(u.Left()))
                Report(DxfSorter.UiText.Translate("Sirged on paralleelsed, vahe") & " " & Mm(gap) & " mm")
                Continue Do
            End If
            ' Nurk nende poolte vahel, millel klõpsati.
            Dim one = SideOf(first, crossing(0)), two = SideOf(second, crossing(0))
            Dim between = Math.Acos(Math.Max(-1.0, Math.Min(1.0, one.Dot(two))))
            Report(DxfSorter.UiText.Translate("nurk") & " " & Degrees(between) & " (" & Degrees(Math.PI - between) & ")")
        Loop
    End Function

    ''' <summary>Elementide pikkus: iga klõps lisab, kontuuri kogupikkus tuleb kaasa.</summary>
    Private Iterator Function StepsMeasureLength() As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Klõpsa elementi, mille pikkust vajad.", AddressOf IsDrawnCurve)
            Yield pick
            Dim members = ContourOf(pick.Hit).Select(Function(found) found.Curve).ToList()
            Dim text = DxfSorter.UiText.Translate("Pikkus") & " " & Mm(pick.Hit.Curve.Length) & " mm"
            If members.Count > 1 Then text &= "   " & DxfSorter.UiText.Translate("kogu kontuur") & " " & Mm(members.Sum(Function(curve) curve.Length)) & " mm"
            Dim ordered = DraftContours.Ordered(members)
            If ordered IsNot Nothing Then text &= "   " & DxfSorter.UiText.Translate("pindala") & " " & Mm(Math.Abs(DraftContours.SignedArea(ordered))) & " mm²"
            Report(text)
        Loop
    End Function

    ' ---------- mõõt joonisele ----------

    Private Function NewDimension(kind As Dimension.EDimType) As Dimension
        Dim item = Dimension.Construct()
        cad.CadFrame.Project.SetDefaults(item)
        Dim style = DimensionLook()
        If style IsNot Nothing Then item.DimensionStyle = style
        item.DimType = kind
        item.Normal = GeoVector.ZAxis
        Return item
    End Function

    ' Mõõdu teksti ja noolte suurus joonise suuruse järgi (CADability vaikestiil on punane ja noolte pikkus 9 mm iga joonise juures).
    Private Function DimensionLook() As CADability.Attribute.DimensionStyle
        Try
            Dim drawn = DrawnPieces()
            Dim height = 2.5
            If drawn.Count > 0 Then
                Dim points = drawn.SelectMany(Function(found) found.Curve.Outline(Math.PI / 4)).ToList()
                Dim side = Math.Max(points.Max(Function(p) p.X) - points.Min(Function(p) p.X), points.Max(Function(p) p.Y) - points.Min(Function(p) p.Y))
                For Each candidate In {2.5, 3.5, 5.0, 7.0, 10.0, 15.0, 20.0, 30.0, 50.0, 100.0}
                    height = candidate
                    If candidate >= side / 45 Then Exit For
                Next
            End If
            Dim list = cad.CadFrame.Project.DimensionStyleList
            If list Is Nothing Then Return Nothing
            Dim name = "Mõõt " & height.ToString("0.#", Globalization.CultureInfo.InvariantCulture)
            Dim known = list.Find(name)
            If known IsNot Nothing Then Return known
            Dim style = list.Current.Clone()
            style.Name = name
            style.TextSize = height
            style.SymbolSize = height * 0.8
            style.TextDist = height * 0.35
            style.ExtLineOffset = height * 0.3
            style.ExtLineExtension = height * 0.5
            Dim ink = If(chosenColour, cad.CadFrame.Project.ColorList.Current)
            style.DimLineColor = ink
            style.ExtLineColor = ink
            style.FontColor = ink
            style.FillColor = ink
            list.Add(style)
            Return style
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: mõõdu stiil", ex.Message)
            Return Nothing
        End Try
    End Function

    Private Sub PlaceDimension(item As Dimension)
        DrawingModel.Add(item)
        lastStructureCount = -1
    End Sub

    ''' <summary>Pikkusmõõt: "X" horisontaalne, "Y" vertikaalne, "" piki kahte punkti.</summary>
    Private Iterator Function StepsDimension(axis As String) As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Klõpsa mõõdu esimest punkti.")
            Yield first
            Dim a = first.Spot
            Dim second = AskSpot("Klõpsa mõõdu teist punkti.", a, Function(p) Ghosts(DraftCurve.Line(a, p)))
            Yield second
            Dim b = second.Spot
            If a.DistanceTo(b) < 0.0000001 Then
                Say("Punktid on samas kohas.")
                Continue Do
            End If
            Dim u = If(axis = "X", New DPoint(1, 0), If(axis = "Y", New DPoint(0, 1), (b - a).Unit())), n = u.Left()
            Dim lines = Function(p As DPoint)
                            Dim a1 = a + (p - a).Dot(n) * n, b1 = b + (p - b).Dot(n) * n
                            Return Ghosts(DraftCurve.Line(a, a1), DraftCurve.Line(b, b1), DraftCurve.Line(a1, b1))
                        End Function
            Dim place As New CadStep With {.Prompt = "Klõpsa mõõtjoone kohta.", .WantsSpot = True, .FreeSpot = True, .Preview = lines}
            Yield place
            Dim item = NewDimension(Dimension.EDimType.DimPoints)
            item.DimLineDirection = New GeoVector(u.X, u.Y, 0)
            item.DimLineRef = Gp(place.Spot)
            item.AddPoint(Gp(a))
            item.AddPoint(Gp(b))
            PlaceDimension(item)
        Loop
    End Function

    Private Iterator Function StepsDimensionRound(diameter As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Klõpsa ringi või kaart.", AddressOf IsRound, "Siin ei ole kaart ega ringi.")
            Yield pick
            Dim round = pick.Hit.Curve
            Dim place As New CadStep With {.Prompt = "Klõpsa mõõdu teksti kohta.", .WantsSpot = True, .FreeSpot = True, .Chosen = New List(Of DraftCurve) From {round},
                .Preview = Function(p) Ghosts(DraftCurve.Line(If(diameter, round.Center - round.Radius * (p - round.Center).Unit(), round.Center), p))}
            Yield place
            Dim item = NewDimension(If(diameter, Dimension.EDimType.DimDiameter, Dimension.EDimType.DimRadius))
            item.AddPoint(Gp(round.Center))
            item.Radius = round.Radius
            item.DimLineRef = Gp(place.Spot)
            PlaceDimension(item)
        Loop
    End Function

    Private Iterator Function StepsDimensionAngle() As IEnumerable(Of CadStep)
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
            If one.Cross(two) < 0 Then
                Dim keep = one
                one = two
                two = keep
            End If
            Dim a = one, b = two
            Dim place As New CadStep With {.Prompt = "Klõpsa mõõdukaare kohta.", .WantsSpot = True, .FreeSpot = True,
                .Preview = Function(p) Ghosts(DraftCurve.ArcBetween(v, v + v.DistanceTo(p) * a, v + v.DistanceTo(p) * b, True))}
            Yield place
            Dim item = NewDimension(Dimension.EDimType.DimAngle)
            Dim far = Math.Max(1, v.DistanceTo(place.Spot))
            item.AddPoint(Gp(v))
            item.AddPoint(Gp(v + far * a))
            item.AddPoint(Gp(v + far * b))
            item.DimLineRef = Gp(place.Spot)
            PlaceDimension(item)
        Loop
    End Function

    ' ---------- vaade ----------

    Private ReadOnly viewTrail As New List(Of BoundingRect)
    Private steadyView As BoundingRect
    Private lastView As BoundingRect
    Private viewChanged As Date
    Private viewSteady As Boolean
    Private savedView As BoundingRect?

    Private Shared Function SameView(a As BoundingRect, b As BoundingRect) As Boolean
        Dim limit = 0.0001 * Math.Max(a.Width, b.Width)
        Return Math.Abs(a.Left - b.Left) < limit AndAlso Math.Abs(a.Right - b.Right) < limit AndAlso Math.Abs(a.Bottom - b.Bottom) < limit
    End Function

    ' Peab meeles vaateid, kus on hetkeks peatutud (kutsutakse RefreshFlatState-ist): "Eelmine vaade" läheb neid mööda tagasi.
    Private Sub NoteView()
        Dim view = TryCast(cad.CadFrame.ActiveView, ModelView)
        If view Is Nothing OrElse Not draftStyle Then Return
        Dim present = view.GetVisibleBoundingRect()
        If present.IsEmpty() OrElse present.Width <= 0 Then Return
        If Not SameView(present, lastView) Then
            If viewSteady Then
                viewTrail.Add(steadyView)
                If viewTrail.Count > 40 Then viewTrail.RemoveAt(0)
            End If
            viewSteady = False
            lastView = present
            viewChanged = Date.UtcNow
        ElseIf Not viewSteady AndAlso (Date.UtcNow - viewChanged).TotalMilliseconds > 500 Then
            viewSteady = True
            steadyView = present
            SmoothCurves()
        End If
    End Sub

    ' CADability jagab kaared ekraanil lõikudeks selle suurenduse järgi, millega neid esimest korda näidati: pärast lähemale suumimist
    ' jäi ring nurgeline. Kui vaade on peatunud ja suurendus tuntavalt muutunud, tehakse kõverad uue täpsusega uuesti.
    Private curveScale As Double

    Private Sub SmoothCurves()
        Dim present = PixelsToMm(1)
        If present <= 0 OrElse (curveScale > 0 AndAlso present > curveScale / 1.4 AndAlso present < curveScale * 20) Then Return
        curveScale = present
        Dim model = cad.CadFrame.Project?.GetActiveModel()
        If model Is Nothing OrElse Not AllPieces().Any(Function(found) found.Curve Is Nothing OrElse found.Curve.IsArc) Then Return
        model.ClearDisplayLists()
        TryCast(cad.CadFrame.ActiveView, ModelView)?.Invalidate()
    End Sub

    Private Sub ShowRect(rect As BoundingRect)
        Dim view = TryCast(cad?.CadFrame.ActiveView, ModelView)
        If view Is Nothing OrElse rect.Width <= 0 OrElse rect.Height <= 0 Then Return
        view.ZoomToRect(rect)
        view.Invalidate()
    End Sub

    Private Sub PreviousView()
        If Not EnsureStarted() Then Return
        If viewTrail.Count = 0 Then
            Report(DxfSorter.UiText.Translate("Varasemat vaadet ei ole."))
            Return
        End If
        Dim target = viewTrail(viewTrail.Count - 1)
        viewTrail.RemoveAt(viewTrail.Count - 1)
        ShowRect(target)
        ' Tagasiminek ise ei lähe vaadete jälge.
        lastView = TryCast(cad.CadFrame.ActiveView, ModelView).GetVisibleBoundingRect()
        steadyView = lastView
        viewSteady = True
    End Sub

    Private Sub SaveView()
        Dim view = TryCast(cad?.CadFrame.ActiveView, ModelView)
        If view Is Nothing Then Return
        savedView = view.GetVisibleBoundingRect()
        Report(DxfSorter.UiText.Translate("Vaade on meelde jäetud."))
    End Sub

    Private Sub RecallView()
        If savedView.HasValue Then ShowRect(savedView.Value) Else Report(DxfSorter.UiText.Translate("Vaadet ei ole veel meelde jäetud."))
    End Sub

    Private Iterator Function StepsZoomWindow() As IEnumerable(Of CadStep)
        Dim box As New CadStep With {.Prompt = "Klõpsa suurendatava ala esimest nurka.", .WantsSet = True, .OnlyFrame = True}
        Yield box
        Dim left = Math.Min(box.FrameA.X, box.FrameB.X), right = Math.Max(box.FrameA.X, box.FrameB.X)
        Dim bottom = Math.Min(box.FrameA.Y, box.FrameB.Y), top = Math.Max(box.FrameA.Y, box.FrameB.Y)
        If right - left > PixelsToMm(4) AndAlso top - bottom > PixelsToMm(4) Then ShowRect(New BoundingRect(left, bottom, right, top))
    End Function

    ''' <summary>Suurendab (factor alla 1) või vähendab vaadet; centred: klõpsatud koht läheb keskele, muidu jääb hiire alla.</summary>
    Private Sub ZoomAt(at As System.Drawing.Point, factor As Double, centred As Boolean)
        Dim view = TryCast(cad?.CadFrame.ActiveView, ModelView)
        If view Is Nothing Then Return
        Dim seen = view.GetVisibleBoundingRect()
        Dim p = PlaceAt(at)
        Dim wide = seen.Width * factor, tall = seen.Height * factor
        If wide < 0.001 OrElse wide > 10000000.0 Then Return
        Dim left = If(centred, p.X - wide / 2, p.X - (p.X - seen.Left) * factor), bottom = If(centred, p.Y - tall / 2, p.Y - (p.Y - seen.Bottom) * factor)
        ShowRect(New BoundingRect(left, bottom, left + wide, bottom + tall))
    End Sub

    ' ---------- teljed nullpunktis ----------

    ' Tühjal joonisel on kohe olemas kaks abijoont läbi nullpunkti (nagu tema 2D CAD-is): neist saab paralleele panna ja lõikepunkti haarata.
    Private Shared ReadOnly axisGuides As New Runtime.CompilerServices.ConditionalWeakTable(Of IGeoObject, Object)

    Private Shared Function IsAxisGuide(item As IGeoObject) As Boolean
        Dim known As Object = Nothing
        Return axisGuides.TryGetValue(item, known)
    End Function

    Private Sub EnsureAxes()
        If cad.CadFrame.Project Is Nothing OrElse DrawingModel.Count > 0 Then Return
        Using quiet = cad.CadFrame.Project.Undo.Suspend()
            For Each along In {New DPoint(1, 0), New DPoint(0, 1)}
                Dim item = MakeShape(DraftCurve.Line(-1.0 * along, along))
                cad.CadFrame.Project.SetDefaults(item)
                MakeAux(item)
                axisGuides.AddOrUpdate(item, True)
                DrawingModel.Add(item)
            Next
        End Using
        lastStructureCount = -1
    End Sub
End Class
