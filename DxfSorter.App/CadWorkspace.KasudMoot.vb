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
        Return value.ToString("0.###", Globalization.CultureInfo.InvariantCulture) & "°"
    End Function

    ''' <summary>Kahe punkti vahe: "" kaugus koos ΔX ja ΔY-ga, "X" ainult horisontaalne, "Y" ainult vertikaalne.</summary>
    Private Iterator Function StepsMeasure(axis As String) As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Klõpsa esimest punkti.")
            ' 1.39.0: enne esimest klõpsu on hiire all oleva elemendi enda mõõt juba näha.
            first.Reading = Function(action)
                                Dim over = PieceNear(action.RawPointer, PixelsToMm(10), AddressOf IsDrawnCurve)
                                If Not over.Found Then Return Nothing
                                If axis = "" OrElse over.Curve.IsArc Then Return SizeOf_(over.Curve)
                                Return {If(axis = "X", "ΔX " & Mm(Math.Abs(over.Curve.B.X - over.Curve.A.X)), "ΔY " & Mm(Math.Abs(over.Curve.B.Y - over.Curve.A.Y)))}
                            End Function
            Yield first
            Dim a = first.Spot
            Dim ending = Function(p As DPoint) If(axis = "X", New DPoint(p.X, a.Y), If(axis = "Y", New DPoint(a.X, p.Y), p))
            Dim second = AskSpot("Klõpsa teist punkti.", a, Function(p) Ghosts(DraftCurve.Line(a, ending(p))))
            second.Reading = Function(action)
                                 Dim reach = action.Pointer - a
                                 If axis = "X" Then Return {"ΔX " & Mm(Math.Abs(reach.X))}
                                 If axis = "Y" Then Return {"ΔY " & Mm(Math.Abs(reach.Y))}
                                 Return {Mm(reach.Size), "ΔX " & Mm(Math.Abs(reach.X)), "ΔY " & Mm(Math.Abs(reach.Y))}
                             End Function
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
            ask.Reading = Function(action) {"X " & Mm(action.Pointer.X), "Y " & Mm(action.Pointer.Y)}
            Yield ask
            Report("X = " & Mm(ask.Spot.X) & "   Y = " & Mm(ask.Spot.Y) & " mm")
        Loop
    End Function

    Private Iterator Function StepsMeasureCircle() As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Vii hiir ringile või kaarele: mõõdud on hiire kõrval. Klõps jätab need alla kirja.", AddressOf IsRound, "Siin ei ole kaart ega ringi.")
            pick.Reading = Function(action)
                               If Not action.Hover.Found Then Return Nothing
                               Dim over = action.Hover.Curve
                               Return {"Ø " & Mm(2 * over.Radius), "R " & Mm(over.Radius), "X " & Mm(over.Center.X) & "  Y " & Mm(over.Center.Y)}
                           End Function
            Yield pick
            Dim round = pick.Hit.Curve
            Report("R = " & Mm(round.Radius) & "   Ø = " & Mm(2 * round.Radius) & "   " & DxfSorter.UiText.Translate("keskpunkt") & " X = " & Mm(round.Center.X) & "  Y = " & Mm(round.Center.Y) &
                If(round.IsCircle, "", "   " & DxfSorter.UiText.Translate("pikkus") & " " & Mm(round.Length) & "   " & DxfSorter.UiText.Translate("nurk") & " " & Degrees(Math.Abs(round.Sweep))))
        Loop
    End Function

    Private Iterator Function StepsMeasureAngle() As IEnumerable(Of CadStep)
        Do
            Dim first = AskItem("Vali esimene sirge.", AddressOf IsStraight, "Siin ei ole sirget.")
            first.Reading = Function(action) If(action.Hover.Found, {"∠ " & LineAngle(action.Hover.Curve)}, Nothing)
            Yield first
            Dim second = AskItem("Vali teine sirge.", Function(found) IsStraight(found) AndAlso Not found.Same(first.Hit), "Siin ei ole teist sirget.")
            second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
            second.Reading = Function(action)
                                 If Not action.Hover.Found Then Return Nothing
                                 Dim meets = DraftGeometry.SupportCrossings(first.Hit.Curve, action.Hover.Curve)
                                 If meets.Count = 0 Then Return {Mm(Math.Abs((action.Hover.Curve.A - first.Hit.Curve.A).Dot(first.Hit.Curve.Heading(0).Left())))}
                                 Dim along = action.Hover.Curve.Heading(0)
                                 If (action.RawPointer - meets(0)).Dot(along) < 0 Then along = -1.0 * along
                                 Return {"∠ " & Degrees(Math.Acos(Math.Max(-1.0, Math.Min(1.0, SideOf(first, meets(0)).Dot(along)))))}
                             End Function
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
            Dim pick = AskItem("Vii hiir elemendile: pikkus on hiire kõrval. Klõps jätab selle koos kogu kontuuriga alla kirja.", AddressOf IsDrawnCurve)
            pick.Reading = Function(action) If(action.Hover.Found, SizeOf_(action.Hover.Curve), Nothing)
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
            Dim height = DimensionHeight()
            Dim list = cad.CadFrame.Project.DimensionStyleList
            If list Is Nothing Then Return Nothing
            ' Stiili nimes on ka värv: teise värviga pandud mõõt ei muuda varasemate mõõtude värvi.
            Dim name = "Mõõt " & height.ToString("0.#", Globalization.CultureInfo.InvariantCulture) & If(chosenColour Is Nothing, "", " " & chosenColour.Name)
            Dim known = list.Find(name)
            If known IsNot Nothing Then Return known
            Dim style = list.Current.Clone()
            style.Name = name
            style.TextSize = height
            ' SymbolSize on CADability-s noole laius, pikkus on kolm korda suurem (enne oli nool tekstist kaks ja pool korda pikem).
            style.SymbolSize = height * 0.33
            ' TextDist on teksti keskkoha kaugus joonest teksti kõrgustes (enne oli tekst joonest kaugel, sest siin oli arv millimeetrites).
            style.TextDist = 0.85
            style.ExtLineOffset = height * 0.3
            style.ExtLineExtension = height * 0.5
            ' Ühe piksli laiune joon jääb suure eraldusega ekraanil vaevu näha; mõõt on siiski kontuurist peenem.
            style.DimLineWidth = ScreenWidth(1.2)
            style.ExtLineWidth = ScreenWidth(1.2)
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
        If item Is Nothing Then
            Say("Siia ei saa mõõtu panna: vali teine koht.")
            Return
        End If
        DrawingModel.Add(item)
        lastStructureCount = -1
    End Sub

    ''' <summary>Pikkusmõõt: "X" horisontaalne, "Y" vertikaalne, "" piki kahte punkti.</summary>
    Private Iterator Function StepsDimension(axis As String) As IEnumerable(Of CadStep)
        Do
            ' 1.39.0: joone peal on kogu joone mõõt kohe näha ja ühe klõpsuga valitud; otspunkti juures saab valida kaks punkti nagu enne.
            Dim first As New CadStep With {.Prompt = "Vii hiir joonele, mida mõõta, ja klõpsa; või klõpsa mõõdu esimest punkti.", .WantsSpot = True, .WantsItem = True, .SpotAtTips = True, .MoreTips = {SnapKind.Quarter}, .Accept = AddressOf IsDrawnCurve,
                .Shape = Function(action) If(action.Hover.Found AndAlso Spans(action.Hover.Curve, axis), OutsideDimension(action.Hover.Curve.A, action.Hover.Curve.B, axis), Nothing)}
            Yield first
            Dim a, b As DPoint
            If first.Gave = StepAnswer.Item AndAlso Spans(first.Hit.Curve, axis) Then
                a = first.Hit.Curve.A
                b = first.Hit.Curve.B
            Else
                a = PointOf(first)
                Dim second As New CadStep With {.Prompt = "Klõpsa mõõdu teist punkti, joont või ringi.", .WantsSpot = True, .WantsItem = True, .SpotAtTips = True, .MoreTips = {SnapKind.Quarter, SnapKind.Middle}, .Accept = AddressOf IsDrawnCurve, .Base = a,
                    .Shape = Function(action) OutsideDimension(a, PointUnder(action), axis)}
                Yield second
                b = PointOf(second)
            End If
            Dim u = AxisHeading(axis, a, b)
            If a.DistanceTo(b) < 0.0000001 OrElse Math.Abs((b - a).Dot(u)) < 0.0000001 Then
                Say(If(a.DistanceTo(b) < 0.0000001, "Punktid on samas kohas.", "Selles suunas on vahe 0: vali teine mõõt või teised punktid."))
                Continue Do
            End If
            Dim place As New CadStep With {.Prompt = "Klõpsa mõõtjoone kohta.", .WantsSpot = True, .FreeSpot = True, .Base = a,
                .Shape = Function(action) LinearDimension(a, b, u, action.RawPointer)}
            Yield place
            PlaceDimension(LinearDimension(a, b, u, place.Spot))
        Loop
    End Function

    ' Joon, millel on mõõdu suunas pikkust (vertikaalsel joonel horisontaalmõõtu ei ole: siis tähendab klõps punkti sellel joonel).
    Private Shared Function Spans(curve As DraftCurve, axis As String) As Boolean
        If curve.IsArc OrElse curve.Endless Then Return False
        Return Math.Abs((curve.B - curve.A).Dot(AxisHeading(axis, curve.A, curve.B))) > 0.000001
    End Function

    ' Mõõdu punkt elemendi järgi: ringil ja kaarel keskpunkt, joonel klõpsule lähim koht.
    Private Shared Function PointOn(curve As DraftCurve, near As DPoint) As DPoint
        Return If(curve.IsArc, curve.Center, curve.Nearest(near))
    End Function

    Private Shared Function PointOf(answer As CadStep) As DPoint
        Return If(answer.Gave = StepAnswer.Item, PointOn(answer.Hit.Curve, answer.Spot), answer.Spot)
    End Function

    Private Shared Function PointUnder(action As StepAction) As DPoint
        Return If(action.Hover.Found, PointOn(action.Hover.Curve, action.RawPointer), action.Pointer)
    End Function

    Private Function OutsideDimension(a As DPoint, b As DPoint, axis As String) As Dimension
        If a.DistanceTo(b) < 0.0000001 Then Return Nothing
        Dim u = AxisHeading(axis, a, b)
        Return LinearDimension(a, b, u, OutsideOf(a, b, u))
    End Function

    ''' <summary>
    ''' Üks mõõdukäsk kõige jaoks (nagu Disaineris): joonel pikkus, ringil läbimõõt, kaarel raadius, kahel sirgel nende vahe või nurk,
    ''' kahel punktil kaugus. Kas mõõt on horisontaalne, vertikaalne või kaldu, ütleb hiire koht mõõtjoont pannes.
    ''' </summary>
    Private Iterator Function StepsDimensionAny() As IEnumerable(Of CadStep)
        Do
            Dim first As New CadStep With {.Prompt = "Vii hiir joonele, ringile või kaarele: mõõt on kohe näha. Klõps valib selle; otsa juures klõps valib punkti.", .WantsSpot = True, .WantsItem = True, .SpotAtTips = True, .Accept = AddressOf IsDrawnCurve,
                .Shape = Function(action)
                             If Not action.Hover.Found Then Return Nothing
                             Dim over = action.Hover.Curve
                             If over.IsArc Then Return RoundDimension(over, BesideRound(over, action.RawPointer), over.IsCircle)
                             Return OutsideDimension(over.A, over.B, "")
                         End Function}
            Yield first
            If first.Gave = StepAnswer.Item AndAlso first.Hit.Curve.IsArc Then
                Dim round = first.Hit.Curve
                ' Teine klõps teisel elemendil: kaugus keskpunktist. Tühjas kohas: läbimõõt või raadius.
                Dim beside As New CadStep With {.Prompt = "Klõpsa mõõdu kohta või teist elementi (siis tuleb kaugus keskpunktist).", .WantsSpot = True, .FreeSpot = True, .WantsItem = True, .Grip = 6, .Holds = True,
                    .Accept = Function(found) IsDrawnCurve(found) AndAlso Not found.Same(first.Hit), .Chosen = New List(Of DraftCurve) From {round},
                    .Shape = Function(action) If(action.Hover.Found, OutsideDimension(round.Center, FootOn(action.Hover.Curve, round.Center), ""), RoundDimension(round, action.RawPointer, round.IsCircle))}
                Yield beside
                If beside.Gave <> StepAnswer.Item Then
                    PlaceDimension(RoundDimension(round, beside.Spot, round.IsCircle))
                    Continue Do
                End If
                For Each ask In StepsPlaceDimension(round.Center, FootOn(beside.Hit.Curve, round.Center), Not beside.Hit.Curve.IsArc)
                    Yield ask
                Next
                Continue Do
            End If
            If first.Gave = StepAnswer.Spot Then
                Dim a = first.Spot
                Dim second As New CadStep With {.Prompt = "Klõpsa mõõdu teist punkti, joont või ringi.", .WantsSpot = True, .WantsItem = True, .SpotAtTips = True, .Accept = AddressOf IsDrawnCurve, .Base = a,
                    .Shape = Function(action) OutsideDimension(a, If(action.Hover.Found, FootOn(action.Hover.Curve, a), action.Pointer), "")}
                Yield second
                ' Punktist jooneni: ristkaugus.
                Dim b = If(second.Gave = StepAnswer.Item, FootOn(second.Hit.Curve, a), second.Spot)
                For Each ask In StepsPlaceDimension(a, b, second.Gave = StepAnswer.Item AndAlso Not second.Hit.Curve.IsArc)
                    Yield ask
                Next
                Continue Do
            End If
            Dim line = first.Hit.Curve
            Dim place As New CadStep With {.Prompt = "Klõpsa mõõtjoone kohta, teist sirget (siis tuleb nende vahe või nurk) või ringi (kaugus keskpunktini).", .WantsSpot = True, .FreeSpot = True, .WantsItem = True, .Grip = 6, .Holds = True,
                .Accept = Function(found) IsDrawnCurve(found) AndAlso Not found.Same(first.Hit), .Chosen = New List(Of DraftCurve) From {line},
                .Shape = Function(action)
                             If Not action.Hover.Found Then Return LinearDimension(line.A, line.B, HeadingByPlace(line.A, line.B, action.RawPointer), action.RawPointer)
                             If action.Hover.Curve.IsArc Then Return OutsideDimension(action.Hover.Curve.Center, FootOn(line, action.Hover.Curve.Center), "")
                             Return BetweenLines(line, first.Spot, action.Hover.Curve, action.RawPointer, Nothing)
                         End Function}
            Yield place
            If place.Gave <> StepAnswer.Item Then
                PlaceDimension(LinearDimension(line.A, line.B, HeadingByPlace(line.A, line.B, place.Spot), place.Spot))
                Continue Do
            End If
            Dim other = place.Hit.Curve, near = place.Spot
            If other.IsArc Then
                For Each ask In StepsPlaceDimension(FootOn(line, other.Center), other.Center, True)
                    Yield ask
                Next
                Continue Do
            End If
            If DraftGeometry.SupportCrossings(line, other).Count = 0 Then
                Dim a = line.At(0.5), b = other.A + (a - other.A).Dot(other.Heading(0)) * other.Heading(0)
                Dim final As New CadStep With {.Prompt = "Klõpsa mõõtjoone kohta.", .WantsSpot = True, .FreeSpot = True, .Chosen = New List(Of DraftCurve) From {line, other},
                    .Shape = Function(action) LinearDimension(a, b, (b - a).Unit(), action.RawPointer)}
                Yield final
                PlaceDimension(LinearDimension(a, b, (b - a).Unit(), final.Spot))
            Else
                Dim arc As New CadStep With {.Prompt = "Klõpsa mõõdukaare kohta.", .WantsSpot = True, .FreeSpot = True, .Chosen = New List(Of DraftCurve) From {line, other},
                    .Shape = Function(action) BetweenLines(line, first.Spot, other, near, action.RawPointer)}
                Yield arc
                PlaceDimension(BetweenLines(line, first.Spot, other, near, arc.Spot))
            End If
        Loop
    End Function

    ' Mõõdu teine ots elemendil: sirgel ristkauguse punkt, ringil ja kaarel keskpunkt.
    Private Shared Function FootOn(curve As DraftCurve, from As DPoint) As DPoint
        Return If(curve.IsArc, curve.Center, curve.At(curve.Locate(from)))
    End Function

    ' square: ristkaugus sirgeni – mõõtjoon jääb alati risti, hiire koht ei tee sellest horisontaalset ega vertikaalset mõõtu.
    Private Iterator Function StepsPlaceDimension(a As DPoint, b As DPoint, square As Boolean) As IEnumerable(Of CadStep)
        If a.DistanceTo(b) < 0.0000001 Then
            Say("Punktid on samas kohas.")
            Return
        End If
        Dim place As New CadStep With {.Prompt = "Klõpsa mõõtjoone kohta.", .WantsSpot = True, .FreeSpot = True, .Base = a,
            .Shape = Function(action) LinearDimension(a, b, If(square, (b - a).Unit(), HeadingByPlace(a, b, action.RawPointer)), action.RawPointer)}
        Yield place
        PlaceDimension(LinearDimension(a, b, If(square, (b - a).Unit(), HeadingByPlace(a, b, place.Spot)), place.Spot))
    End Function

    ''' <summary>Mõõtjoone siht hiire koha järgi: punktide kohal või all horisontaalne, kõrval vertikaalne, mujal piki punkte.</summary>
    Private Function HeadingByPlace(a As DPoint, b As DPoint, p As DPoint) As DPoint
        Dim left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X), bottom = Math.Min(a.Y, b.Y), top = Math.Max(a.Y, b.Y)
        Dim slack = 0.000001
        If right - left < slack Then Return New DPoint(0, 1)
        If top - bottom < slack Then Return New DPoint(1, 0)
        Dim overOrUnder = p.X >= left AndAlso p.X <= right AndAlso (p.Y > top OrElse p.Y < bottom)
        Dim beside = p.Y >= bottom AndAlso p.Y <= top AndAlso (p.X < left OrElse p.X > right)
        ' Joone lähedal jääb mõõt piki joont: horisontaalne või vertikaalne tuleb siis, kui hiir on punktide ristkülikust väljas.
        If overOrUnder Then Return New DPoint(1, 0)
        If beside Then Return New DPoint(0, 1)
        Return (b - a).Unit()
    End Function

    Private Shared Function BesideRound(round As DraftCurve, p As DPoint) As DPoint
        Dim along = p - round.Center
        If along.Size < 0.0000001 Then along = New DPoint(1, 1)
        Return round.Center + (round.Radius * 1.25) * along.Unit()
    End Function

    ' Kahe sirge vahe (paralleelsed) või nurk nende poolte vahel, millel klõpsati; place Nothing: koht enne klõpsu.
    Private Function BetweenLines(one As DraftCurve, nearOne As DPoint, two As DraftCurve, nearTwo As DPoint, place As DPoint?) As Dimension
        Dim meets = DraftGeometry.SupportCrossings(one, two)
        If meets.Count = 0 Then
            Dim a = one.At(0.5), b = two.A + (a - two.A).Dot(two.Heading(0)) * two.Heading(0)
            If a.DistanceTo(b) < 0.0000001 Then Return Nothing
            Return LinearDimension(a, b, (b - a).Unit(), If(place, OutsideOf(a, b, (b - a).Unit())))
        End If
        Dim v = meets(0)
        Dim first = TowardsFrom(one, nearOne, v), second = TowardsFrom(two, nearTwo, v)
        Dim middle = first + second
        If middle.Size < 0.0000001 Then middle = first.Left()
        Return AngleDimension(v, first, second, If(place, v + 0.6 * Math.Min(v.DistanceTo(nearOne), v.DistanceTo(nearTwo)) * middle.Unit()))
    End Function

    Private Shared Function TowardsFrom(line As DraftCurve, near As DPoint, v As DPoint) As DPoint
        Dim along = line.Heading(0)
        Return If((line.Nearest(near) - v).Dot(along) < 0, -1.0 * along, along)
    End Function

    Private Iterator Function StepsDimensionRound(diameter As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Vii hiir ringile või kaarele: mõõt on kohe näha. Klõps valib selle.", AddressOf IsRound, "Siin ei ole kaart ega ringi.")
            pick.Shape = Function(action) If(action.Hover.Found, RoundDimension(action.Hover.Curve, BesideRound(action.Hover.Curve, action.RawPointer), diameter), Nothing)
            Yield pick
            Dim round = pick.Hit.Curve
            Dim place As New CadStep With {.Prompt = "Klõpsa mõõdu teksti kohta.", .WantsSpot = True, .FreeSpot = True, .Chosen = New List(Of DraftCurve) From {round},
                .Shape = Function(action) RoundDimension(round, action.RawPointer, diameter)}
            Yield place
            PlaceDimension(RoundDimension(round, place.Spot, diameter))
        Loop
    End Function

    Private Iterator Function StepsDimensionAngle() As IEnumerable(Of CadStep)
        Do
            Dim first = AskItem("Vali esimene sirge.", AddressOf IsStraight, "Siin ei ole sirget.")
            Yield first
            Dim second = AskItem("Vali teine sirge.", Function(found) IsStraight(found) AndAlso Not found.Same(first.Hit), "Siin ei ole teist sirget.")
            second.Chosen = New List(Of DraftCurve) From {first.Hit.Curve}
            second.Shape = Function(action)
                               If Not action.Hover.Found OrElse DraftGeometry.SupportCrossings(first.Hit.Curve, action.Hover.Curve).Count = 0 Then Return Nothing
                               Return BetweenLines(first.Hit.Curve, first.Spot, action.Hover.Curve, action.RawPointer, Nothing)
                           End Function
            Yield second
            Dim crossing = DraftGeometry.SupportCrossings(first.Hit.Curve, second.Hit.Curve)
            If crossing.Count = 0 Then
                Say("Sirged on paralleelsed: nurka ei ole.")
                Continue Do
            End If
            Dim place As New CadStep With {.Prompt = "Klõpsa mõõdukaare kohta.", .WantsSpot = True, .FreeSpot = True, .Chosen = New List(Of DraftCurve) From {first.Hit.Curve, second.Hit.Curve},
                .Shape = Function(action) BetweenLines(first.Hit.Curve, first.Spot, second.Hit.Curve, second.Spot, action.RawPointer)}
            Yield place
            PlaceDimension(BetweenLines(first.Hit.Curve, first.Spot, second.Hit.Curve, second.Spot, place.Spot))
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
        Dim world = view.Projection.PointWorld2D(at)
        Dim p = If(draftStyle, PlaceAt(at), New DPoint(world.x, world.y))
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
