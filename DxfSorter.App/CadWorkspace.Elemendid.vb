Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Runtime.CompilerServices
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Drafting

' 1.37.0: joonise elemendid Joonestuse käskudele. CADability mudelis võib kontuur olla üks murdjoon või teekond; käsud töötavad
' elementidega (joon, kaar, ring), nagu tema 2D CAD-is. Kui käsk muudab murdjoone ühte külge, lahutatakse ainult see murdjoon
' elementideks (kiht, värv ja joonetüüp jäävad); puutumata objektid jäävad täpselt nii, nagu need failist tulid.
Partial Friend NotInheritable Class CadWorkspace

    Private pieceCache As List(Of Piece)
    ' Lahti lõigatud ringid ja nurgad, millest ümardus või faas tehti: mälus objekti juures, faili ei salvestata.
    Private Shared ReadOnly openedRings As New ConditionalWeakTable(Of IGeoObject, Object)
    Private Shared ReadOnly cornerWorks As New ConditionalWeakTable(Of IGeoObject, CornerWork)

    ''' <summary>Üks nurgatöö (ümardus, faas, sälk): kõik selle elemendid kannavad sama märki. Koht arvutatakse naabritest, sest joonist
    ''' võib vahepeal nihutada, peegeldada ja venitada.</summary>
    Private NotInheritable Class CornerWork
    End Class

    Private Shared Function CornerWorkOf(item As IGeoObject) As CornerWork
        Dim known As CornerWork = Nothing
        If item IsNot Nothing Then cornerWorks.TryGetValue(item, known)
        Return known
    End Function

    Friend Shared Function Gp(p As DPoint) As GeoPoint
        Return New GeoPoint(p.X, p.Y, 0)
    End Function

    Friend Shared Function Dp(p As GeoPoint) As DPoint
        Return New DPoint(p.x, p.y)
    End Function

    Friend Function PlaceAt(at As System.Drawing.Point) As DPoint
        Return Dp(cad.CadFrame.ActiveView.Projection.DrawingPlanePoint(at))
    End Function

    ' Mitu millimeetrit on ekraanil nii mitu pikslit (100 % suurendusega ekraani järgi).
    Friend Function PixelsToMm(pixels As Double) As Double
        Return cad.CadFrame.ActiveView.Projection.DeviceToWorldFactor * pixels * Math.Max(1.0, DeviceDpi / 96.0)
    End Function

    ' ---------- objektist elementideks ----------

    Private Shared Function RoundOf(shape As Ellipse) As DraftCurve
        If Not shape.IsCircle Then Return Nothing
        Dim turn = shape.MajorAxis.x * shape.MinorAxis.y - shape.MajorAxis.y * shape.MinorAxis.x
        If Math.Abs(turn) < 0.99 * shape.Radius * shape.Radius Then Return Nothing
        Dim center = Dp(shape.Center)
        Dim start = (Dp(shape.StartPoint) - center).Angle
        Dim result = DraftCurve.Arc(center, shape.Radius, start, If(turn < 0, -shape.SweepParameter, shape.SweepParameter))
        Dim opened As Object = Nothing
        If openedRings.TryGetValue(shape, opened) Then result.Opened = True
        Return result
    End Function

    Private Shared Sub AddPieces(item As IGeoObject, part As IGeoObject, guide As Boolean, result As List(Of Piece))
        Dim add = Sub(curve As DraftCurve)
                      If curve Is Nothing OrElse (Not curve.IsArc AndAlso curve.Length < 0.0000001) Then Return
                      curve.Endless = guide
                      result.Add(New Piece With {.Item = item, .Index = result.Count, .Curve = curve, .Guide = guide})
                  End Sub
        Dim straight = TryCast(part, Line)
        If straight IsNot Nothing Then
            add(DraftCurve.Line(Dp(straight.StartPoint), Dp(straight.EndPoint)))
            Return
        End If
        Dim round = TryCast(part, Ellipse)
        If round IsNot Nothing Then
            add(RoundOf(round))
            Return
        End If
        Dim chain = TryCast(part, Polyline)
        If chain IsNot Nothing Then
            Dim corners = chain.Vertices
            For corner = 0 To corners.Length - 2
                add(DraftCurve.Line(Dp(corners(corner)), Dp(corners(corner + 1))))
            Next
            If chain.IsClosed AndAlso corners.Length > 2 Then add(DraftCurve.Line(Dp(corners(corners.Length - 1)), Dp(corners(0))))
            Return
        End If
        Dim path = TryCast(part, CADability.GeoObject.Path)
        If path IsNot Nothing Then
            For Each side In path.Curves
                AddPieces(item, TryCast(side, IGeoObject), guide, result)
            Next
        End If
    End Sub

    ''' <summary>Objekti elemendid. Objektil, mille kuju käsud ei tunne, on üks element ilma kõverata.</summary>
    Friend Shared Function PiecesOf(item As IGeoObject) As List(Of Piece)
        Dim result = RawPieces(item)
        Dim kind = KindOfItem(item)
        If kind <> DraftLayers.Contour Then
            For index = 0 To result.Count - 1
                Dim found = result(index)
                found.Kind = kind
                result(index) = found
            Next
        End If
        Return result
    End Function

    Private Shared ReadOnly layerKinds As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

    ' Paindejoon on oma kihil või katkendjoonega; telg ja mõõt oma kihil. Lõikekontuur on pidevjoon.
    Private Shared Function KindOfItem(item As IGeoObject) As Integer
        Dim layerName = If(item.Layer?.Name, "")
        Dim kind As Integer
        If Not layerKinds.TryGetValue(layerName, kind) Then
            kind = DraftLayers.KindOf(layerName)
            layerKinds(layerName) = kind
        End If
        If kind <> DraftLayers.Contour Then Return kind
        Dim pattern = TryCast(item, CADability.Attribute.ILinePattern)?.LinePattern
        Return If(pattern?.Pattern IsNot Nothing AndAlso pattern.Pattern.Length > 0, DraftLayers.Bend, DraftLayers.Contour)
    End Function

    Private Shared Function RawPieces(item As IGeoObject) As List(Of Piece)
        Dim result As New List(Of Piece)
        Dim guide = IsAuxObject(item)
        Dim path = TryCast(item, CADability.GeoObject.Path)
        ' Teekond, milles on mõni tundmatu kõver (splain), jääb üheks objektiks: osadeks lahutades kaoks see osa ära.
        Dim whole = path IsNot Nothing AndAlso path.Curves.Any(Function(side) Not KnownCurve(TryCast(side, IGeoObject)))
        If Not whole Then AddPieces(item, item, guide, result)
        If result.Count = 0 Then result.Add(New Piece With {.Item = item, .Index = 0, .Guide = guide})
        Return result
    End Function

    Private Shared Function KnownCurve(part As IGeoObject) As Boolean
        If TypeOf part Is Line OrElse TypeOf part Is Polyline Then Return True
        Dim round = TryCast(part, Ellipse)
        If round IsNot Nothing Then Return RoundOf(round) IsNot Nothing
        Dim path = TryCast(part, CADability.GeoObject.Path)
        Return path IsNot Nothing AndAlso path.Curves.All(Function(side) KnownCurve(TryCast(side, IGeoObject)))
    End Function

    ''' <summary>Joonise kõik elemendid (peidetud abijooned välja arvatud). Nimekiri tehakse uuesti ainult siis, kui mudel muutus.</summary>
    Friend Function AllPieces() As List(Of Piece)
        If pieceCache Is Nothing Then
            Dim result As New List(Of Piece)
            Dim model = cad?.CadFrame.Project?.GetActiveModel()
            If model IsNot Nothing Then
                For index = 0 To model.Count - 1
                    result.AddRange(PiecesOf(model(index)))
                Next
            End If
            pieceCache = result
        End If
        Return pieceCache
    End Function

    Private Sub PiecesChanged(item As IGeoObject)
        pieceCache = Nothing
    End Sub

    Private Sub PiecesChanged(items As IGeoObject())
        pieceCache = Nothing
    End Sub

    Private Sub PieceReshaped(sender As IGeoObject, change As GeoObjectChange)
        pieceCache = Nothing
    End Sub

    ' Mudeli sündmused (HookModel): iga lisamine, eemaldamine ja muutmine teeb elementide nimekirja aegunuks.
    Private Sub WatchPieces(model As Model, watch As Boolean)
        pieceCache = Nothing
        If model Is Nothing Then Return
        If watch Then
            AddHandler model.GeoObjectAddedEvent, AddressOf PiecesChanged
            AddHandler model.GeoObjectRemovedEvent, AddressOf PiecesChanged
            AddHandler model.GeoObjectsAddedEvent, AddressOf PiecesChanged
            AddHandler model.GeoObjectsRemovedEvent, AddressOf PiecesChanged
            AddHandler model.GeoObjectDidChangeEvent, AddressOf PieceReshaped
        Else
            RemoveHandler model.GeoObjectAddedEvent, AddressOf PiecesChanged
            RemoveHandler model.GeoObjectRemovedEvent, AddressOf PiecesChanged
            RemoveHandler model.GeoObjectsAddedEvent, AddressOf PiecesChanged
            RemoveHandler model.GeoObjectsRemovedEvent, AddressOf PiecesChanged
            RemoveHandler model.GeoObjectDidChangeEvent, AddressOf PieceReshaped
        End If
    End Sub

    ' ---------- otsimine ----------

    ''' <summary>Lähim element (reach = kaugus millimeetrites). Peidetud abijooni ei arvestata; võrdse kauguse korral võidab joonis abijoone ees.</summary>
    Friend Function PieceNear(p As DPoint, reach As Double, accept As Func(Of Piece, Boolean)) As Piece
        Dim best As Piece = Nothing
        Dim bestDistance = reach
        Dim slack = reach * 0.15
        For Each found In AllPieces()
            If found.Curve Is Nothing OrElse (found.Guide AndAlso Not auxShown) Then Continue For
            Dim distance = found.Curve.Distance(p)
            If distance > reach Then Continue For
            ' Paindejoon lõpeb kontuuri nurgas: seal võidab kontuur.
            If found.Guide OrElse found.Kind <> DraftLayers.Contour Then distance += slack
            If distance >= bestDistance AndAlso best.Found Then Continue For
            If accept IsNot Nothing AndAlso Not accept(found) Then Continue For
            bestDistance = distance
            best = found
        Next
        Return best
    End Function

    ''' <summary>Tekst, splain, mõõt vms hiire all (CADability enda otsing).</summary>
    Friend Function OtherObjectNear(action As CADability.Actions.Action, at As System.Drawing.Point) As Piece
        If Not AllPieces().Any(Function(found) found.Curve Is Nothing) Then Return Nothing
        Try
            Dim under = action.GetObjectsUnderCursor(at)
            If under Is Nothing Then Return Nothing
            For index = 0 To under.Count - 1
                Dim item = under(index)
                Dim known = AllPieces().FirstOrDefault(Function(found) found.Curve Is Nothing AndAlso found.Item Is item)
                If known.Found Then Return known
            Next
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
        Return Nothing
    End Function

    ''' <summary>Raami sisse tervenisti jäävad elemendid.</summary>
    Friend Function PiecesInFrame(inside As Func(Of DPoint, Boolean), accept As Func(Of Piece, Boolean)) As List(Of Piece)
        Dim result As New List(Of Piece)
        For Each found In AllPieces()
            If found.Guide AndAlso Not auxShown Then Continue For
            If accept IsNot Nothing AndAlso Not accept(found) Then Continue For
            If found.Curve IsNot Nothing Then
                If found.Curve.Outline(Math.PI / 12).All(inside) Then result.Add(found)
            Else
                Dim box = found.Item.GetBoundingBox()
                If inside(New DPoint(box.Xmin, box.Ymin)) AndAlso inside(New DPoint(box.Xmax, box.Ymax)) Then result.Add(found)
            End If
        Next
        Return result
    End Function

    ''' <summary>
    ''' Nurk hiire juures: punkt, kus saavad kokku kahe joonise elemendi otsad. Nurgas lõppev paindejoon ei sega; kui seal on koos
    ''' rohkem kui kaks kontuuri elementi, ei ole nurk selge ja elemendid tuleb klõpsata ükshaaval.
    ''' </summary>
    Friend Function CornerNear(p As DPoint, accept As Func(Of Piece, Boolean), ByRef first As Piece, ByRef second As Piece, ByRef vertex As DPoint) As Boolean
        Dim reach = PixelsToMm(11)
        Dim ends As New List(Of (Place As DPoint, Owner As Piece))
        For Each found In AllPieces()
            If found.Curve Is Nothing OrElse found.Guide OrElse found.Curve.IsCircle OrElse found.Curve.Distance(p) > reach Then Continue For
            If Not accept(found) Then Continue For
            ends.Add((found.Curve.A, found))
            ends.Add((found.Curve.B, found))
        Next
        For Each kind In {DraftLayers.Contour, DraftLayers.Bend, DraftLayers.Note}
            For Each spot In ends.Where(Function(one) one.Owner.Kind = kind AndAlso one.Place.DistanceTo(p) <= reach).OrderBy(Function(one) one.Place.DistanceTo(p))
                Dim together = ends.Where(Function(one) one.Owner.Kind = kind AndAlso one.Place.DistanceTo(spot.Place) <= DraftContours.Touch).ToList()
                If together.Count <> 2 OrElse together(0).Owner.Same(together(1).Owner) Then Continue For
                first = together(0).Owner
                second = together(1).Owner
                vertex = spot.Place
                Return True
            Next
        Next
        Return False
    End Function

    ''' <summary>Kontuur, kuhu element kuulub (otstest koos olevad joonise elemendid).</summary>
    Friend Function ContourOf(member As Piece) As List(Of Piece)
        If member.Curve Is Nothing Then Return New List(Of Piece) From {member}
        Dim drawn = DrawnPieces().Where(Function(found) found.Kind = member.Kind).ToList()
        Dim index = drawn.FindIndex(Function(found) found.Same(member))
        If index < 0 Then Return New List(Of Piece) From {member}
        Return DraftContours.GroupOf(drawn.Select(Function(found) found.Curve).ToList(), index).Select(Function(number) drawn(number)).ToList()
    End Function

    ''' <summary>Joonise elemendid ilma abijoonte ja kujuta objektideta.</summary>
    Friend Function DrawnPieces() As List(Of Piece)
        Return AllPieces().Where(Function(found) found.Curve IsNot Nothing AndAlso Not found.Guide).ToList()
    End Function

    ''' <summary>Lõikekontuuri elemendid (ilma paindejoonte ja märkusteta). Kui neid ei ole, siis kõik elemendid: kogu joonis võib olla
    ''' katkendjoonega või oma kihil ja lahtisi otsi peab ikka näitama.</summary>
    Friend Function ContourPieces() As List(Of Piece)
        Dim drawn = DrawnPieces()
        Dim contour = drawn.Where(Function(found) found.Kind = DraftLayers.Contour).ToList()
        Return If(contour.Count = 0, drawn, contour)
    End Function

    ''' <summary>Punkt, mille poole sälk läheb: kinnise kontuuri sisse; lahtisel elemendil hiire poole.</summary>
    Private Function InwardFrom(member As Piece, center As DPoint) As DPoint
        Dim t = member.Curve.Locate(center)
        Dim m = member.Curve.At(t)
        Dim n = member.Curve.Heading(t).Left()
        If member.Curve.IsCircle Then Return member.Curve.Center
        Dim ordered = DraftContours.Ordered(ContourOf(member).Select(Function(found) found.Curve).ToList())
        If ordered IsNot Nothing Then
            Dim pace = Math.Max(0.0001, Math.Min(0.01, member.Curve.Length / 1000))
            Return If(DraftContours.Contains(ordered, m + pace * n), m + n, m - n)
        End If
        Dim action = TryCast(cad.CadFrame.ActiveAction, StepAction)
        Dim side = If(action Is Nothing, 1.0, (action.RawPointer - m).Dot(n))
        Return If(side < 0, m - n, m + n)
    End Function

    ' ---------- joonisele panemine ja muutmine ----------

    ''' <summary>CADability objekt elemendi kujust (ilma omadusteta).</summary>
    Private Shared Function MakeShape(curve As DraftCurve) As IGeoObject
        If Not curve.IsArc Then
            Dim straight = Line.Construct()
            straight.SetTwoPoints(Gp(curve.A), Gp(curve.B))
            Return straight
        End If
        Dim round = Ellipse.Construct()
        If curve.IsCircle Then
            round.SetCirclePlaneCenterRadius(Plane.XYPlane, Gp(curve.Center), curve.Radius)
        Else
            round.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, Gp(curve.Center), curve.Radius, curve.StartAngle, curve.Sweep)
            If curve.Opened Then openedRings.AddOrUpdate(round, True)
        End If
        Return round
    End Function

    Private ReadOnly Property DrawingModel As Model
        Get
            Return cad.CadFrame.Project.GetActiveModel()
        End Get
    End Property

    ''' <summary>Üks tagasivõtmise samm kogu selle töö kohta.</summary>
    Private Sub AsOneStep(work As System.Action)
        Using frame = cad.CadFrame.Project.Undo.UndoFrame
            work()
        End Using
        lastStructureCount = -1
    End Sub

    ''' <summary>Uus objekt joonisele: abijoon või ülal valitud värvi, tüübi ja paksusega joon.</summary>
    Private Sub PlaceNew(item As IGeoObject, aux As Boolean)
        cad.CadFrame.Project.SetDefaults(item)
        If aux Then MakeAux(item) Else StyleDrawn(item)
        DrawingModel.Add(item)
        lastStructureCount = -1
    End Sub

    Private Sub Draw(curve As DraftCurve, aux As Boolean)
        If curve Is Nothing OrElse curve.Length < 0.0000001 Then Return
        PlaceNew(MakeShape(curve), aux)
    End Sub

    Private Sub Draw(curves As IEnumerable(Of DraftCurve), aux As Boolean)
        AsOneStep(Sub()
                      For Each curve In curves
                          Draw(curve, aux)
                      Next
                  End Sub)
    End Sub

    ''' <summary>Objekt sama kihi, värvi, joonetüübi ja paksusega mis eeskuju.</summary>
    Private Function Like_(model As IGeoObject, curve As DraftCurve) As IGeoObject
        Dim item = MakeShape(curve)
        cad.CadFrame.Project.SetDefaults(item)
        item.CopyAttributes(model)
        Return item
    End Function

    ''' <summary>Ühe elemendi uus kuju (tühi nimekiri = element kaob).</summary>
    Private Structure Reshaped
        Public Source As Piece
        Public Result As List(Of DraftCurve)
        ''' <summary>Uus kuju on nurgatöö osa (ümarduse raadiuse muutmine).</summary>
        Public Work As CornerWork

        Public Sub New(source As Piece, ParamArray result As DraftCurve())
            Me.Source = source
            Me.Result = result.Where(Function(curve) curve IsNot Nothing).ToList()
        End Sub
    End Structure

    ''' <summary>
    ''' Muudab elemente ja lisab uued (kõik üks tagasivõtmise samm). Murdjoon, mille küljed lihtsalt nihkuvad, jääb murdjooneks; muidu
    ''' lahutatakse muudetav objekt elementideks. Tagastab lisatud objektid samas järjekorras mis added.
    ''' </summary>
    Private Function Rework(changes As IEnumerable(Of Reshaped), Optional added As IEnumerable(Of DraftCurve) = Nothing) As List(Of IGeoObject)
        Dim fresh As New List(Of IGeoObject)
        Dim list = changes.ToList()
        AsOneStep(Sub()
                      Dim model = DrawingModel
                      Dim pattern As IGeoObject = Nothing
                      For Each group In list.GroupBy(Function(change) change.Source.Item)
                          Dim item = group.Key
                          If pattern Is Nothing Then pattern = item
                          Dim parts = PiecesOf(item)
                          Dim shapes As New List(Of DraftCurve)
                          Dim works As New List(Of CornerWork)
                          Dim onlyMoved = True
                          For Each part In parts
                              Dim index = part.Index
                              Dim change = group.Where(Function(one) one.Source.Index = index).ToList()
                              If change.Count = 0 Then
                                  shapes.Add(part.Curve)
                                  works.Add(Nothing)
                              Else
                                  shapes.AddRange(change(0).Result)
                                  works.AddRange(change(0).Result.Select(Function(curve) change(0).Work))
                                  If change(0).Result.Count <> 1 OrElse change(0).Result(0).IsArc Then onlyMoved = False
                              End If
                          Next
                          Dim chain = TryCast(item, Polyline)
                          If chain IsNot Nothing AndAlso onlyMoved AndAlso StaysChain(shapes, chain.IsClosed) Then
                              Dim corners = shapes.Select(Function(curve) Gp(curve.A)).ToList()
                              If Not chain.IsClosed Then corners.Add(Gp(shapes(shapes.Count - 1).B))
                              Dim whole = Polyline.FromPoints(corners.ToArray(), chain.IsClosed)
                              cad.CadFrame.Project.SetDefaults(whole)
                              whole.CopyAttributes(chain)
                              model.Remove(item)
                              model.Add(whole)
                              Continue For
                          End If
                          model.Remove(item)
                          For order = 0 To shapes.Count - 1
                              Dim curve = shapes(order)
                              If curve Is Nothing OrElse curve.Length < 0.0000001 Then Continue For
                              Dim made = Like_(item, curve)
                              Dim work = If(works(order), If(parts.Count = 1 AndAlso shapes.Count = 1, CornerWorkOf(item), Nothing))
                              If work IsNot Nothing Then cornerWorks.AddOrUpdate(made, work)
                              model.Add(made)
                          Next
                      Next
                      If added Is Nothing Then Return
                      For Each curve In added
                          Dim made As IGeoObject
                          If pattern Is Nothing Then
                              made = MakeShape(curve)
                              cad.CadFrame.Project.SetDefaults(made)
                              StyleDrawn(made)
                          Else
                              made = Like_(pattern, curve)
                          End If
                          model.Add(made)
                          fresh.Add(made)
                      Next
                  End Sub)
        Return fresh
    End Function

    Private Shared Function StaysChain(shapes As List(Of DraftCurve), closed As Boolean) As Boolean
        If shapes.Count = 0 Then Return False
        For index = 0 To shapes.Count - If(closed, 1, 2)
            If shapes(index).B.DistanceTo(shapes((index + 1) Mod shapes.Count).A) > 0.0000001 Then Return False
        Next
        Return True
    End Function

    ' ---------- nihe, pööre, mõõtkava, peegeldus ----------

    Private Shared Function AsModOp(move As DraftMove) As ModOp
        Dim v = move.Values()
        Dim matrix = New Double(2, 3) {}
        matrix(0, 0) = v(0) : matrix(0, 1) = v(1) : matrix(0, 3) = v(2)
        matrix(1, 0) = v(3) : matrix(1, 1) = v(4) : matrix(1, 3) = v(5)
        matrix(2, 2) = If(Math.Abs(move.Factor - 1) < 0.000000001, 1.0, move.Factor)
        Return New ModOp(matrix)
    End Function

    Private Shared Function Mirrors(move As DraftMove) As Boolean
        Dim v = move.Values()
        Return v(0) * v(4) - v(1) * v(3) < 0
    End Function

    ''' <summary>
    ''' Peegeldatud koopia objektist, milles on kaari. Muidu jääks kaarele alla vaatav normaal (DXF-is 0,0,-1) ja osa programme,
    ''' ka laseri faili tegemine, loeb selle valesti. Nothing, kui teisendus ei peegelda või objektis kaari ei ole.
    ''' </summary>
    Private Function FlatRound(item As IGeoObject, move As DraftMove) As IGeoObject
        If Not Mirrors(move) OrElse Not HasRound(item) Then Return Nothing
        Dim twin = item.Clone()
        twin.Modify(AsModOp(move))
        FaceUp(twin)
        Dim opened As Object = Nothing
        If openedRings.TryGetValue(item, opened) Then openedRings.AddOrUpdate(twin, opened)
        Return twin
    End Function

    Private Shared Function PartsOf(item As IGeoObject) As List(Of IGeoObject)
        Dim result As New List(Of IGeoObject)
        Dim path = TryCast(item, CADability.GeoObject.Path)
        If path IsNot Nothing Then
            result.AddRange(path.Curves.OfType(Of IGeoObject)())
        ElseIf TypeOf item Is Block Then
            For index = 0 To item.NumChildren - 1
                result.Add(item.Child(index))
            Next
        End If
        Return result
    End Function

    Private Shared Function HasRound(item As IGeoObject) As Boolean
        Return TypeOf item Is Ellipse OrElse PartsOf(item).Any(AddressOf HasRound)
    End Function

    ' Sama kõver, normaal üles: väike telg vastupidi ja nurgad vastasmärgiga.
    Private Shared Sub FaceUp(item As IGeoObject)
        Dim round = TryCast(item, Ellipse)
        If round Is Nothing Then
            For Each part In PartsOf(item)
                FaceUp(part)
            Next
            Return
        End If
        If round.Plane.Normal.z > 0 Then Return
        Dim sweep = round.SweepParameter
        round.SetEllipseArcCenterAxis(round.Center, round.MajorAxis, -round.MinorAxis, -round.StartParameter, If(Math.Abs(sweep) > 2 * Math.PI - 0.000000001, Math.Abs(sweep), -sweep))
    End Sub

    ''' <summary>
    ''' Rakendab teisendused valitud elementidele. Üks teisendus originaalile (copies = False) või iga teisendus uue koopiana. Kui
    ''' valitud on kogu objekt, jääb see samaks objektiks (murdjoon, tekst, splain); osa murdjoonest lahutatakse elementideks.
    ''' </summary>
    Private Sub Transform(picked As List(Of Piece), moves As IEnumerable(Of DraftMove), copies As Boolean)
        AsOneStep(Sub()
                      Dim model = DrawingModel
                      Dim partial_ As New List(Of Reshaped)
                      Dim twins As New Dictionary(Of (CornerWork, Integer), CornerWork)
                      For Each group In picked.GroupBy(Function(found) found.Item).ToList()
                          Dim item = group.Key
                          Dim whole = PiecesOf(item).Count = group.Count()
                          If copies Then
                              Dim number = 0
                              For Each change In moves
                                  number += 1
                                  If whole Then
                                      Dim twin = FlatRound(item, change)
                                      Dim flat = twin IsNot Nothing
                                      If Not flat Then twin = item.Clone()
                                      If TypeOf item IsNot Block Then twin.CopyAttributes(item)
                                      If Not flat Then twin.Modify(AsModOp(change))
                                      ' Koopia ümardus on omaette nurgatöö: kustutamisel taastub koopia nurk.
                                      Dim work = CornerWorkOf(item)
                                      If work IsNot Nothing Then
                                          Dim fresh As CornerWork = Nothing
                                          If Not twins.TryGetValue((work, number), fresh) Then
                                              fresh = New CornerWork()
                                              twins((work, number)) = fresh
                                          End If
                                          cornerWorks.AddOrUpdate(twin, fresh)
                                      End If
                                      model.Add(twin)
                                  Else
                                      For Each found In group
                                          model.Add(Like_(item, found.Curve.Moved(change)))
                                      Next
                                  End If
                              Next
                          ElseIf whole Then
                              Dim turned = FlatRound(item, moves.First())
                              If turned Is Nothing Then
                                  item.Modify(AsModOp(moves.First()))
                              Else
                                  If TypeOf item IsNot Block Then turned.CopyAttributes(item)
                                  Dim work = CornerWorkOf(item)
                                  If work IsNot Nothing Then cornerWorks.AddOrUpdate(turned, work)
                                  model.Remove(item)
                                  model.Add(turned)
                              End If
                          Else
                              For Each found In group
                                  partial_.Add(New Reshaped(found, found.Curve.Moved(moves.First())))
                              Next
                          End If
                      Next
                      If partial_.Count > 0 Then Rework(partial_)
                  End Sub)
    End Sub

    ' ---------- kustutamine ----------

    ''' <summary>
    ''' Kustutab elemendid. Käsuga tehtud ümarduse, faasi või sälgu kustutamisel taastub nurk (nagu tema 2D CAD-is): naabrid pikenevad
    ''' oma lõikepunktini. Kui kustutatakse ainult osa sälgust, jääb muu nii, nagu on. Tagastab, mitu nurka jäi taastamata.
    ''' </summary>
    Private Function Erase_(picked As List(Of Piece), restoreCorners As Boolean) As Integer
        Dim unrestored = 0
        AsOneStep(Sub()
                      Dim changes = If(restoreCorners, RestoredCorners(picked, unrestored), New List(Of Reshaped))
                      For Each found In picked.Where(Function(one) one.Curve IsNot Nothing)
                          changes.Add(New Reshaped(found))
                      Next
                      If changes.Count > 0 Then Rework(changes)
                      For Each item In picked.Where(Function(one) one.Curve Is Nothing).Select(Function(one) one.Item).Distinct().ToList()
                          DrawingModel.Remove(item)
                      Next
                  End Sub)
        Return unrestored
    End Function

    Private Sub ReportErased(count As Integer, unrestored As Integer)
        Dim culture = Globalization.CultureInfo.CurrentCulture
        Report(DxfSorter.UiText.Translate("Kustutatud elemente:") & " " & count.ToString(culture) &
               If(unrestored = 0, "", "   " & DxfSorter.UiText.Translate("Nurki, mis jäid lahti:") & " " & unrestored.ToString(culture)))
    End Sub

    ''' <summary>Kustutab ülal valitud objektid (Delete, nupp Kustuta valitud, Ctrl+X). Teljed jäävad alles.</summary>
    Private Function EraseSelected() As Boolean
        Dim picked = SelectedPieces().Where(Function(found) Not IsAxisGuide(found.Item)).ToList()
        If picked.Count = 0 Then Return False
        cad.CadFrame.SelectedObjects = New GeoObjectList()
        ReportErased(picked.Count, Erase_(picked, True))
        RefreshMarks()
        Return True
    End Function

    ' Naabrite uus kuju, kui kustutatavate hulgas on terveid nurgatöid. Üks naaber võib olla kahe kustutatava nurga vahel: teine nurk
    ' muudab siis juba muudetud kuju. Üksteise otsas olevad nurgatööd (faas ja ümardus selle otsas) taastatakse koos.
    Private Function RestoredCorners(picked As List(Of Piece), ByRef unrestored As Integer) As List(Of Reshaped)
        Dim touched = picked.Where(Function(found) found.Curve IsNot Nothing AndAlso CornerWorkOf(found.Item) IsNot Nothing).ToList()
        If touched.Count = 0 Then Return New List(Of Reshaped)
        Dim gone As New HashSet(Of (IGeoObject, Integer))(picked.Select(Function(found) (found.Item, found.Index)))
        Dim sizes As New Dictionary(Of CornerWork, Integer)
        For Each found In DrawnPieces()
            Dim work = CornerWorkOf(found.Item)
            If work Is Nothing Then Continue For
            Dim count = 0
            sizes.TryGetValue(work, count)
            sizes(work) = count + 1
        Next
        Dim tips As New TipIndex(DrawnPieces().Where(Function(found) Not gone.Contains((found.Item, found.Index))))
        Dim shapes As New Dictionary(Of (IGeoObject, Integer), (Owner As Piece, Curve As DraftCurve))
        Dim merged As New Dictionary(Of (IGeoObject, Integer), Piece)
        Dim actual = Function(found As Piece) As Piece
                         Dim other As Piece = Nothing
                         While merged.TryGetValue((found.Item, found.Index), other)
                             found = other
                         End While
                         Return found
                     End Function
        Dim shapeOf = Function(found As Piece) As DraftCurve
                          Dim known As (Owner As Piece, Curve As DraftCurve) = Nothing
                          Return If(shapes.TryGetValue((found.Item, found.Index), known), known.Curve, found.Curve)
                      End Function
        For Each numbers In DraftContours.Groups(touched.Select(Function(found) found.Curve).ToList())
            Dim members = numbers.Select(Function(number) touched(number)).ToList()
            Dim outer = FreeTips(members.Select(Function(found) found.Curve).ToList())
            ' Lahti jääb nurk ainult siis, kui kustutatava kõrvale jääb midagi alles (terve detaili kustutamisel ei jää).
            Dim leftOpen = If(outer.Any(Function(tip) tips.Ends(tip)), 1, 0)
            ' Iga nurgatöö peab olema selles rühmas tervikuna; osa sälgu kustutamine ei muuda serva.
            If members.GroupBy(Function(found) CornerWorkOf(found.Item)).Any(Function(work) Not sizes.ContainsKey(work.Key) OrElse work.Count() <> sizes(work.Key)) Then
                unrestored += leftOpen
                Continue For
            End If
            Dim one As Piece = Nothing, two As Piece = Nothing
            If outer.Count = 2 Then
                one = tips.At(outer(0), members(0).Kind)
                two = tips.At(outer(1), members(0).Kind)
            End If
            If Not one.Found OrElse Not two.Found Then
                unrestored += leftOpen
                Continue For
            End If
            one = actual(one)
            two = actual(two)
            If one.Same(two) Then
                ' Sälk täisringil: mõlemal pool on sama kaar.
                Dim rest = shapeOf(one)
                If rest IsNot Nothing AndAlso rest.IsArc AndAlso Not rest.IsCircle Then
                    shapes((one.Item, one.Index)) = (one, DraftCurve.Circle(rest.Center, rest.Radius))
                Else
                    unrestored += leftOpen
                End If
                Continue For
            End If
            Dim corner = DraftCorners.Restore(shapeOf(one), outer(0), shapeOf(two), outer(1))
            If corner.Problem <> "" Then
                unrestored += leftOpen
                Continue For
            End If
            shapes((one.Item, one.Index)) = (one, corner.First)
            shapes((two.Item, two.Index)) = (two, corner.Second)
            If corner.Second Is Nothing Then merged((two.Item, two.Index)) = one
        Next
        Return shapes.Values.Select(Function(change) New Reshaped(change.Owner, change.Curve)).ToList()
    End Function

    ' Nurgatöö elementide otsad, mis ei puutu omavahel kokku (seal algavad naabrid).
    Private Shared Function FreeTips(curves As List(Of DraftCurve)) As List(Of DPoint)
        Return DraftContours.Joints(curves).Where(Function(joint) joint.Count = 1).Select(Function(joint) joint.Place).ToList()
    End Function

    ''' <summary>Elementide otsad koha järgi (suurel joonisel ei otsita iga nurga jaoks kogu joonist läbi).</summary>
    Private NotInheritable Class TipIndex
        Private Const Cell As Double = 0.02
        Private ReadOnly cells As New Dictionary(Of (Long, Long), List(Of (Place As DPoint, Owner As Piece)))

        Public Sub New(pieces As IEnumerable(Of Piece))
            For Each found In pieces
                If found.Curve Is Nothing OrElse found.Curve.IsCircle Then Continue For
                For Each tip In {found.Curve.A, found.Curve.B}
                    Dim key = (CLng(Math.Floor(tip.X / Cell)), CLng(Math.Floor(tip.Y / Cell)))
                    Dim list As List(Of (Place As DPoint, Owner As Piece)) = Nothing
                    If Not cells.TryGetValue(key, list) Then
                        list = New List(Of (Place As DPoint, Owner As Piece))
                        cells(key) = list
                    End If
                    list.Add((tip, found))
                Next
            Next
        End Sub

        ''' <summary>Kas selles punktis lõpeb mõni element (mis tahes liiki).</summary>
        Public Function Ends(tip As DPoint) As Boolean
            Return {DraftLayers.Contour, DraftLayers.Bend, DraftLayers.Note}.Any(Function(kind) EndsAt(tip, kind).Count > 0)
        End Function

        ''' <summary>
        ''' Sama liiki (kontuur, paindejoon) element, mille ots on selles punktis. Kui neid on mitu, ei ole naaber selge ja vastust ei
        ''' ole: vale joone pikendamine rikuks joonise. Paindejoont kontuuri naabriks ei võeta ka siis, kui kontuuri külge enam ei ole.
        ''' </summary>
        Public Function At(tip As DPoint, kind As Integer, Optional except As Piece = Nothing) As Piece
            Dim near = EndsAt(tip, kind, except)
            Return If(near.Count = 1, near(0), Nothing)
        End Function

        Private Function EndsAt(tip As DPoint, kind As Integer, Optional except As Piece = Nothing) As List(Of Piece)
            Dim near As New List(Of Piece)
            Dim cx = CLng(Math.Floor(tip.X / Cell)), cy = CLng(Math.Floor(tip.Y / Cell))
            For dx = -1L To 1L
                For dy = -1L To 1L
                    Dim list As List(Of (Place As DPoint, Owner As Piece)) = Nothing
                    If Not cells.TryGetValue((cx + dx, cy + dy), list) Then Continue For
                    For Each entry In list
                        Dim owner = entry.Owner
                        If owner.Kind <> kind OrElse (except.Found AndAlso owner.Same(except)) OrElse entry.Place.DistanceTo(tip) > DraftContours.Touch Then Continue For
                        If Not near.Any(Function(known) known.Same(owner)) Then near.Add(owner)
                    Next
                Next
            Next
            Return near
        End Function
    End Class

    ' ---------- endised nurgad (haaramine) ----------

    Private oldCorners As List(Of DPoint)
    Private oldCornersFor As List(Of Piece)

    ''' <summary>Ümarduse, faasi või sälgu algne nurk: seda saab haarata nagu tema 2D CAD-is ("virtual corner").</summary>
    Private Function OldCornerSpots() As List(Of DPoint)
        Dim pieces = AllPieces()
        If oldCorners IsNot Nothing AndAlso oldCornersFor Is pieces Then Return oldCorners
        Dim result As New List(Of DPoint)
        Dim works = pieces.Where(Function(found) found.Curve IsNot Nothing AndAlso CornerWorkOf(found.Item) IsNot Nothing).GroupBy(Function(found) CornerWorkOf(found.Item)).ToList()
        If works.Count > 0 Then
            Dim tips As New TipIndex(DrawnPieces().Where(Function(found) CornerWorkOf(found.Item) Is Nothing))
            For Each group In works
                Dim outer = FreeTips(group.Select(Function(found) found.Curve).ToList())
                If outer.Count <> 2 Then Continue For
                Dim one = tips.At(outer(0), group.First().Kind), two = tips.At(outer(1), group.First().Kind)
                If Not one.Found OrElse Not two.Found OrElse one.Same(two) Then Continue For
                Dim corner = DraftCorners.Restore(one.Curve, outer(0), two.Curve, outer(1))
                If corner.Problem = "" AndAlso corner.Second IsNot Nothing Then result.Add(corner.Vertex)
            Next
        End If
        oldCorners = result
        oldCornersFor = pieces
        Return result
    End Function

    ''' <summary>Uued elemendid on üks nurgatöö (kustutamisel taastub nurk).</summary>
    Private Shared Sub RememberCorner(made As IEnumerable(Of IGeoObject))
        Dim work As New CornerWork()
        For Each item In made
            cornerWorks.AddOrUpdate(item, work)
        Next
    End Sub
End Class
