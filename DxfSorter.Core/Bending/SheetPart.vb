Imports System.IO
Imports DxfSorter.Drafting

Namespace Bending

    ''' <summary>
    ''' 1.40.0 (Jüri 25.12.2026: "3D osa pead korralikult üle vaatama, tee täpselt 1/1 nagu disainer"): lehtdetail Joonestuse 3D-s. Nagu
    ''' tema 3D CAD-is: põhiplaadi servast tõmmates tekib paine ja sein. Detail hoitakse lahtilaotusena (põhiplaadi kontuur, seinad servade
    ''' küljes, avad), ruumiline keha voldib sellest BentSolidStep – sama kuju läheb Painutusse ja lahtilaotusse, midagi ei arvutata kaks korda.
    ''' Iga muudatus teeb uue objekti (tagasivõtmine toob vana keha koos vana kirjeldusega tagasi).
    ''' </summary>
    Partial Public NotInheritable Class SheetPart

        ''' <summary>
        ''' Koht seina raamis: U piki serva, V servast väljapoole; Right/Far: kaugus loetakse seina paremast servast või otsast. V algab painde
        ''' ala lõpust ja U seina tegelikust otsast (suletud nurgas laiem): nii püsib koht paigas ka siis, kui raadius või nurk muutub.
        ''' </summary>
        Public Structure Anchor
            Public U As Double
            Public Right As Boolean
            Public V As Double
            Public Far As Boolean
        End Structure

        ''' <summary>Sein, mis on pandud põhiplaadi (Parent = 0) või teise seina serva külge.</summary>
        Public NotInheritable Class Flange
            Public Property Id As Integer
            Public Property Parent As Integer
            ''' <summary>Serv, mille küljes sein on: põhiplaadil lahtilaotuse punktid, seinal koht selle raamis. Materjal on A → B vasakul.</summary>
            Public Property A As Anchor
            Public Property B As Anchor
            ''' <summary>Välismõõt: seina otsast painde välispinnani.</summary>
            Public Property Height As Double
            Public Property Angle As Double = 90
            Public Property Radius As Double
            Public Property Up As Boolean = True
            ''' <summary>Kui kaugel serva otstest sein algab ja lõpeb.</summary>
            Public Property FromStart As Double
            Public Property FromEnd As Double
            ''' <summary>
            ''' True: seina välispind on serva kohal, plaadi välismõõt jääb samaks (BySoft Designeris ja joonistel tavaline); False: paine
            ''' algab servast ja sein tuleb plaadist väljapoole (Boosti tõmbamine).
            ''' </summary>
            Public Property Inside As Boolean

            Public Function Copy() As Flange
                Return DirectCast(MemberwiseClone(), Flange)
            End Function
        End Class

        ''' <summary>Ava või väljalõige; Owner 0 = põhiplaat (lahtilaotuse koordinaadid), muidu seina raam.</summary>
        Public NotInheritable Class Cutout
            Public Property Owner As Integer
            Public Property Curves As New List(Of DraftCurve)
        End Class

        ''' <summary>Seina raam lahtilaotuses: P0 on serva algus, U piki serva, N väljapoole.</summary>
        Public NotInheritable Class Frame
            Public Property P0 As DPoint
            Public Property U As DPoint
            Public Property N As DPoint
            Public Property Length As Double
            ''' <summary>Painde tsooni laius ja kogu riba sügavus.</summary>
            Public Property Zone As Double
            Public Property Depth As Double
            ''' <summary>Kui palju algab paine servast seespool.</summary>
            Public Property Inset As Double
            ''' <summary>Kui palju on sein painde taga kummaltki otsast laiem (suletud nurk).</summary>
            Public Property Before As Double
            Public Property After As Double

            Public Function Place(spot As Anchor) As DPoint
                Return P0 + If(spot.Right, Length + After - spot.U, spot.U - Before) * U + If(spot.Far, Depth - spot.V, Zone + spot.V) * N
            End Function

            Public Function Anchored(p As DPoint) As Anchor
                Dim along = (p - P0).Dot(U), out = (p - P0).Dot(N)
                Dim right = along > Length / 2, far = out > (Zone + Depth) / 2
                Return New Anchor With {.U = If(right, Length + After - along, along + Before), .Right = right, .V = If(far, Depth - out, out - Zone), .Far = far}
            End Function

            ''' <summary>Painde alguse kaugus seina välispinnast (avade kohad loetakse sellest: raadiuse muutudes jääb mõõt samaks).</summary>
            Public Property Rise As Double

            Friend ReadOnly Property Move As DraftMove
                Get
                    ' Raami koordinaadid (piki, välja) lahtilaotusse; pööre vastupäeva, kui N on U-st vasakul, muidu peegeldus.
                    Dim turn = DraftMove.Turn(New DPoint(0, 0), U.Angle)
                    Dim flip = If(U.Cross(N) > 0, DraftMove.Shift(New DPoint(0, 0)), DraftMove.Mirror(New DPoint(0, 0), New DPoint(1, 0)))
                    Return DraftMove.Shift(New DPoint(0, Rise)).Followed(flip).Followed(turn).Followed(DraftMove.Shift(P0))
                End Get
            End Property
        End Class

        Public Property Thickness As Double = 2
        Public Property KFactor As Double = BentSolidStep.KFactor
        ''' <summary>Põhiplaadi kontuur (kinnine, vastupäeva).</summary>
        Public ReadOnly Property Outline As New List(Of DraftCurve)
        Public ReadOnly Property Flanges As New List(Of Flange)
        Public ReadOnly Property Cutouts As New List(Of Cutout)
        ''' <summary>Juba olemas painded (detail tuli STEP-ist või lahtilaotusest): lahtilaotuse koordinaadid.</summary>
        Public ReadOnly Property Marks As New List(Of DrawingBendMark)
        ''' <summary>Punkt seinas, mis jääb paigale.</summary>
        Public Property Root As DPoint
        ''' <summary>Kahe kõrvuti seina nurk: lahti (kumbki algab teise painde kõrvalt), servad kokku või üks üle teise.</summary>
        Public Property Joint As CornerJoint = CornerJoint.Open
        ''' <summary>Pilu suletud nurgas.</summary>
        Public Property JointGap As Double = 0.2

        Public Enum CornerJoint
            Open
            Touch
            Overlap
        End Enum

        Public Function Copy() As SheetPart
            Dim result As New SheetPart With {.Thickness = Thickness, .KFactor = KFactor, .Root = Root, .Joint = Joint, .JointGap = JointGap, .Material = Material}
            result.Corners.AddRange(Corners.Select(Function(one) one.Copy()))
            result.Outline.AddRange(Outline)
            result.Flanges.AddRange(Flanges.Select(Function(wall) wall.Copy()))
            result.Cutouts.AddRange(Cutouts.Select(Function(cut) New Cutout With {.Owner = cut.Owner, .Curves = cut.Curves.ToList()}))
            result.Marks.AddRange(Marks)
            Return result
        End Function

        ''' <summary>Uus plaat kinnisest kontuurist. Nothing: kontuur ei ole kinni.</summary>
        Public Shared Function Plate(contour As IList(Of DraftCurve), holes As IEnumerable(Of List(Of DraftCurve)), thickness As Double) As SheetPart
            Dim ordered = DraftContours.Ordered(contour)
            If ordered Is Nothing OrElse thickness <= 0 Then Return Nothing
            If DraftContours.SignedArea(ordered) < 0 Then ordered = Enumerable.Reverse(ordered).Select(Function(curve) curve.Reversed()).ToList()
            Dim result As New SheetPart With {.Thickness = thickness}
            result.Outline.AddRange(ordered)
            For Each hole In holes
                result.Cutouts.Add(New Cutout With {.Curves = hole.ToList()})
            Next
            result.Root = InnerSpot(ordered)
            Return result
        End Function

        ''' <summary>Punkt kontuuri sees, servadest eemal.</summary>
        Public Shared Function InnerSpot(ordered As IList(Of DraftCurve)) As DPoint
            Dim points = ordered.SelectMany(Function(curve) curve.Outline(Math.PI / 12)).ToList()
            Dim left = points.Min(Function(p) p.X), right = points.Max(Function(p) p.X), bottom = points.Min(Function(p) p.Y), top = points.Max(Function(p) p.Y)
            Dim best = points(0), bestRoom = -1.0
            For i = 1 To 19
                For j = 1 To 19
                    Dim p As New DPoint(left + (right - left) * i / 20, bottom + (top - bottom) * j / 20)
                    If Not DraftContours.Contains(ordered, p) Then Continue For
                    Dim room = ordered.Min(Function(curve) curve.Distance(p))
                    If room > bestRoom Then
                        bestRoom = room
                        best = p
                    End If
                Next
            Next
            Return best
        End Function

        ''' <summary>Tagasilöök välimisest nurgast painde alguseni.</summary>
        Private Function Setback(wall As Flange) As Double
            Dim half = wall.Angle * Math.PI / 360
            Return (wall.Radius + Thickness) * If(wall.Angle <= 90, Math.Tan(half), 1.0)
        End Function

        Public Function ZoneOf(wall As Flange) As Double
            Return ZoneFor(wall.Angle, wall.Radius, Thickness, KFactor)
        End Function

        ''' <summary>Painde ala laius lahtilaotusel; kinnisel äärepaindel sama rusikareegel mis Painutuses (mahaarvamine 0,43·t).</summary>
        Private Shared Function ZoneFor(angle As Double, radius As Double, thickness As Double, factor As Double) As Double
            If ClosedHem.IsHem(angle) Then Return 2 * ClosedHem.OuterSetback(radius, thickness) - ClosedHem.DefaultFactor * thickness
            Return angle * Math.PI / 180 * (radius + factor * thickness)
        End Function

        ''' <summary>Väikseim välismõõt, millega seinal on veel tasane osa.</summary>
        Public Function LeastHeight(wall As Flange) As Double
            Return Setback(wall) + LeastFlat(wall)
        End Function

        ' Voltimine loeb kuni 1 mm (või 2 % painde ala laiusest) riba painde taga painde enda osaks: tasast osa peab olema rohkem.
        Private Function LeastFlat(wall As Flange) As Double
            Return Math.Max(1.5, 0.03 * ZoneOf(wall))
        End Function

        ' "Sees" sein teise seina kogu otsa laiuselt: selle seina riba on juba painde osa võrra lühem ja paine algab riba otsast.
        Private Shared Function Absorbed(wall As Flange) As Boolean
            Return wall.Parent <> 0 AndAlso wall.Inside AndAlso wall.A.Far AndAlso wall.B.Far AndAlso wall.FromStart < 0.001 AndAlso wall.FromEnd < 0.001
        End Function

        ' Naabersein samas põhiplaadi nurgas, kui mõlemad on "sees" ja algavad nurgast: nende painded saavad nurgas kokku.
        Private Function Joined(wall As Flange, corner As DPoint) As Flange
            If wall.Parent <> 0 OrElse Not wall.Inside Then Return Nothing
            Dim starts = Function(one As Flange)
                             If New DPoint(one.A.U, one.A.V).DistanceTo(corner) < 0.001 Then Return one.FromStart < 0.001
                             If New DPoint(one.B.U, one.B.V).DistanceTo(corner) < 0.001 Then Return one.FromEnd < 0.001
                             Return False
                         End Function
            If Not starts(wall) Then Return Nothing
            Dim u = New DPoint(wall.B.U - wall.A.U, wall.B.V - wall.A.V).Unit()
            For Each other In Flanges
                If other Is wall OrElse other.Parent <> 0 OrElse Not other.Inside OrElse Not starts(other) Then Continue For
                ' Ainult kumer nurk; nõgusas nurgas lähevad ribad laiali.
                Dim v = New DPoint(other.B.U - other.A.U, other.B.V - other.A.V).Unit()
                Dim before = New DPoint(other.B.U, other.B.V).DistanceTo(corner) < 0.001
                Dim turn = If(before, v.Cross(u), u.Cross(v))
                If turn > 0.05 Then Return other
            Next
            Return Nothing
        End Function

        ' Kui kaugel nurgast sein algab, et selle painde algus oleks naaberseina painde algusega ühes punktis.
        Private Function CornerRoom(wall As Flange, corner As DPoint) As Double
            Dim other = Joined(wall, corner)
            If other Is Nothing Then Return 0
            Dim u = New DPoint(wall.B.U - wall.A.U, wall.B.V - wall.A.V).Unit(), v = New DPoint(other.B.U - other.A.U, other.B.V - other.A.V).Unit()
            ' Sisenurk külgede vahel.
            Dim inner = Math.PI - Math.Acos(Math.Max(-1.0, Math.Min(1.0, u.Dot(v))))
            Return (Setback(other) + Setback(wall) * Math.Cos(inner)) / Math.Sin(inner)
        End Function

        ' Suletud nurga laiendus algab painde alast natuke eemal, et see ei loeks painde osaks.
        Private Const StepOut As Double = 0.1

        ' Suletud nurk: sein läheb painde taga naaberseina poole edasi. Ainult täisnurga ja kahe samale poole 90° seina korral.
        Private Function Reach(wall As Flange, corner As DPoint) As Double
            If Joint = CornerJoint.Open Then Return 0
            Dim other = Joined(wall, corner)
            If other Is Nothing OrElse other.Up <> wall.Up OrElse Math.Abs(wall.Angle - 90) > 0.001 OrElse Math.Abs(other.Angle - 90) > 0.001 Then Return 0
            Dim u = New DPoint(wall.B.U - wall.A.U, wall.B.V - wall.A.V).Unit(), v = New DPoint(other.B.U - other.A.U, other.B.V - other.A.V).Unit()
            If Math.Abs(u.Dot(v)) > 0.0001 Then Return 0
            Dim left = If(Joint = CornerJoint.Overlap AndAlso Flanges.IndexOf(wall) < Flanges.IndexOf(other), 0.0, Thickness + JointGap)
            Return Math.Max(0, Setback(other) - left)
        End Function

        ''' <summary>Seinte raamid lahtilaotuses.</summary>
        Public Function Frames() As Dictionary(Of Integer, Frame)
            Dim result As New Dictionary(Of Integer, Frame)
            For Each wall In Flanges
                Dim a, b As DPoint
                If wall.Parent = 0 Then
                    a = New DPoint(wall.A.U, wall.A.V)
                    b = New DPoint(wall.B.U, wall.B.V)
                Else
                    Dim base = result(wall.Parent)
                    a = base.Place(wall.A)
                    b = base.Place(wall.B)
                End If
                Dim u = (b - a).Unit(), n = -1.0 * u.Left()
                Dim zone = ZoneOf(wall), inset = If(wall.Inside AndAlso Not Absorbed(wall), Setback(wall), 0.0)
                ' Naaberseinad samuti "sees": nende painded saaksid nurgas kokku, kumbki sein algab teise painde kõrvalt.
                Dim first = Math.Max(wall.FromStart, CornerRoom(wall, a)), last = Math.Max(wall.FromEnd, CornerRoom(wall, b))
                ' Seina otsas olev "sees" sein võtab selle välismõõdust oma painde osa.
                Dim taken = Flanges.Where(Function(one) one.Parent = wall.Id AndAlso Absorbed(one)).Select(AddressOf Setback).DefaultIfEmpty(0).Max()
                result(wall.Id) = New Frame With {.P0 = a + first * u - inset * n, .U = u, .N = n, .Length = a.DistanceTo(b) - first - last,
                    .Zone = zone, .Depth = zone + Math.Max(0, wall.Height - Setback(wall)) - taken, .Inset = inset, .Rise = zone - Setback(wall),
                    .Before = If(wall.Parent = 0, Reach(wall, a), 0.0), .After = If(wall.Parent = 0, Reach(wall, b), 0.0)}
            Next
            Return result
        End Function

        Public NotInheritable Class Layout
            Public Property Outline As New List(Of DraftCurve)
            Public Property Cutouts As New List(Of List(Of DraftCurve))
            Public Property Marks As New List(Of DrawingBendMark)
            ''' <summary>Millise seina painde joon (sama järjekord nagu Marks); 0 = detailiga kaasa tulnud paine.</summary>
            Public Property Owners As New List(Of Integer)
            Public Property Problem As String = ""
        End Class

        ''' <summary>Lahtilaotus: kontuur koos seinte ribadega, avad ja paindejooned.</summary>
        Public Function Flatten() As Layout
            Dim result As New Layout
            result.Outline.AddRange(Outline)
            result.Marks.AddRange(Marks)
            result.Owners.AddRange(Marks.Select(Function(mark) 0))
            Dim known = Frames()
            For Each wall In Flanges
                Dim frame = known(wall.Id)
                If frame.Length < 0.5 Then
                    result.Problem = "Sein on liiga lühike: nihked servade otstest on suuremad kui serv."
                    Return result
                End If
                If wall.Height < LeastHeight(wall) - 0.0001 Then
                    result.Problem = "Seina kõrgus on painde jaoks liiga väike."
                    Return result
                End If
                If frame.Depth - frame.Zone < LeastFlat(wall) - 0.0001 Then
                    result.Problem = "Seina kõrgus on kahe painde jaoks liiga väike."
                    Return result
                End If
                Dim p0 = frame.P0, p1 = frame.P0 + frame.Length * frame.U
                ' Serv ise on painde algusest Inset võrra väljas.
                Dim e0 = p0 + frame.Inset * frame.N, e1 = p1 + frame.Inset * frame.N
                Dim index = result.Outline.FindIndex(Function(curve) Not curve.IsArc AndAlso curve.Heading(0).Dot(frame.U) > 0.999999 AndAlso
                    curve.Covers(e0, 0.001) AndAlso curve.Covers(e1, 0.001))
                If index < 0 Then
                    result.Problem = "Serva, mille küljes sein oli, enam ei ole."
                    Return result
                End If
                Dim edge = result.Outline(index)
                Dim out = frame.Depth * frame.N
                Dim path As New List(Of DPoint)
                ' Ühine nurk naaberseinaga: nurgaruut kaob, naaberkülg algab selle seina painde algusest.
                Dim previous = If(wall.Parent = 0, Joined(wall, New DPoint(wall.A.U, wall.A.V)), Nothing), following = If(wall.Parent = 0, Joined(wall, New DPoint(wall.B.U, wall.B.V)), Nothing)
                ' Naabersein on juba paigas: selle nurk on tehtud.
                If previous IsNot Nothing AndAlso edge.A.DistanceTo(e0) < 0.001 Then previous = Nothing
                If following IsNot Nothing AndAlso edge.B.DistanceTo(e1) < 0.001 Then following = Nothing
                If previous IsNot Nothing Then
                    path.Add(p0 + known(previous.Id).Inset * known(previous.Id).N)
                    path.Add(p0)
                    Dim place = (index + result.Outline.Count - 1) Mod result.Outline.Count
                    If Not result.Outline(place).IsArc AndAlso result.Outline(place).B.DistanceTo(edge.A) < 0.001 AndAlso edge.A.DistanceTo(path(0)) > 0.001 Then result.Outline(place) = DraftCurve.Line(result.Outline(place).A, path(0))
                Else
                    path.Add(edge.A)
                    path.AddRange(Notched(edge.A, e0, frame, -1.0))
                End If
                If frame.Before > 0.001 Then
                    path.Add(p0 + (frame.Zone + StepOut) * frame.N)
                    path.Add(p0 + (frame.Zone + StepOut) * frame.N - frame.Before * frame.U)
                End If
                path.Add(p0 + out - frame.Before * frame.U)
                path.Add(p1 + out + frame.After * frame.U)
                If frame.After > 0.001 Then
                    path.Add(p1 + (frame.Zone + StepOut) * frame.N + frame.After * frame.U)
                    path.Add(p1 + (frame.Zone + StepOut) * frame.N)
                End If
                If following IsNot Nothing Then
                    Dim beyond = p1 + known(following.Id).Inset * known(following.Id).N
                    path.Add(p1)
                    path.Add(beyond)
                    Dim place = (index + 1) Mod result.Outline.Count
                    If Not result.Outline(place).IsArc AndAlso result.Outline(place).A.DistanceTo(edge.B) < 0.001 AndAlso edge.B.DistanceTo(beyond) > 0.001 Then result.Outline(place) = DraftCurve.Line(beyond, result.Outline(place).B)
                Else
                    path.AddRange(Enumerable.Reverse(Notched(edge.B, e1, frame, 1.0)))
                    path.Add(edge.B)
                End If
                Dim parts As New List(Of DraftCurve)
                For k = 1 To path.Count - 1
                    If path(k - 1).DistanceTo(path(k)) > 0.0005 Then parts.Add(DraftCurve.Line(path(k - 1), path(k)))
                Next
                result.Outline.RemoveAt(index)
                result.Outline.InsertRange(index, parts)
                Dim mid = frame.Zone / 2 * frame.N
                result.Marks.Add(New DrawingBendMark With {.X1 = (p0 + mid).X, .Y1 = (p0 + mid).Y, .X2 = (p1 + mid).X, .Y2 = (p1 + mid).Y, .Angle = wall.Angle, .Up = wall.Up,
                    .Radius = wall.Radius, .Length = frame.Length, .Zone = If(ClosedHem.IsHem(wall.Angle), frame.Zone, Double.NaN)})
                result.Owners.Add(wall.Id)
            Next
            Straighten(result.Outline)
            result.Problem = Finished(result.Outline, known)
            If result.Problem <> "" Then Return result
            If Crosses(result.Outline) Then result.Problem = "Seinad kattuvad lahtilaotuses: tee mõni sein lühemaks või nihuta seda serva otsast eemale."
            For Each cut In Cutouts
                If cut.Owner = 0 Then
                    result.Cutouts.Add(cut.Curves.ToList())
                ElseIf known.ContainsKey(cut.Owner) Then
                    Dim move = known(cut.Owner).Move
                    result.Cutouts.Add(cut.Curves.Select(Function(curve) curve.Moved(move)).ToList())
                End If
            Next
            If result.Problem = "" Then result.Problem = LostCutout(result, known)
            Return result
        End Function

        ' Ava, mis pärast muudatust jääks detailist välja, üle serva või uue seina painde alasse: 3D-s seda ei oleks, lahtilaotusel aga küll.
        Private Shared Function LostCutout(flat As Layout, known As Dictionary(Of Integer, Frame)) As String
            For Each cut In flat.Cutouts
                Dim points = cut.SelectMany(Function(curve) curve.Outline(Math.PI / 12)).ToList()
                If points.Any(Function(p) Not DraftContours.Contains(flat.Outline, p) AndAlso Not flat.Outline.Any(Function(edge) edge.Distance(p) < 0.001)) OrElse
                    flat.Outline.Any(Function(edge) cut.Any(Function(curve) DraftGeometry.Crossings(edge, curve, 0.0001).Count > 0)) Then
                    Return "Üks ava jääks detailist välja või serva peale. Nihuta või kustuta see ava enne."
                End If
                For Each frame In known.Values
                    If Overlaps(cut, frame.P0, frame.U, frame.N, frame.Length, frame.Zone) Then Return "Üks ava jääks painde alasse. Nihuta või kustuta see ava enne, või pane sein plaadist väljapoole."
                Next
            Next
            Return ""
        End Function

        ''' <summary>Kas kinnine kontuur (ava) ulatub painde alasse: ristkülik nurgast p0 suunas u (pikkus) ja n (laius). Täpne ka kaarel ja kaldu
        ''' ristkülikul; ainult puudutamine ei loe.</summary>
        Private Shared Function Overlaps(cut As IList(Of DraftCurve), p0 As DPoint, u As DPoint, n As DPoint, length As Double, zone As Double) As Boolean
            Const inset As Double = 0.002
            If length <= 2 * inset OrElse zone <= 2 * inset Then Return False
            Dim a = p0 + inset * u + inset * n, b = a + (length - 2 * inset) * u, c = b + (zone - 2 * inset) * n, d = a + (zone - 2 * inset) * n
            Dim within = Function(p As DPoint)
                             Dim along = (p - a).Dot(u), out = (p - a).Dot(n)
                             Return along >= 0 AndAlso along <= length - 2 * inset AndAlso out >= 0 AndAlso out <= zone - 2 * inset
                         End Function
            Dim sides = {DraftCurve.Line(a, b), DraftCurve.Line(b, c), DraftCurve.Line(c, d), DraftCurve.Line(d, a)}
            If cut.Any(Function(curve) within(curve.At(0.25)) OrElse within(curve.At(0.75)) OrElse sides.Any(Function(side) DraftGeometry.Crossings(side, curve, 0.0001).Count > 0)) Then Return True
            ' Ava on painde alast suurem ja katab selle täielikult.
            Return DraftContours.Contains(cut.ToList(), a)
        End Function

        ''' <summary>
        ''' Servast painde alguseni seina ühel küljel. Kui sein algab serva otsast, siis lihtsalt välja; kui paine on servast seespool ja
        ''' kõrval jätkub plaat, siis leevenduslõige: pool paksust lai ja pool paksust painde algusest sügavam (nagu BySoft Designeris 0,5).
        ''' </summary>
        Private Function Notched(corner As DPoint, start As DPoint, frame As Frame, side As Double) As List(Of DPoint)
            If frame.Inset < 0.001 Then Return New List(Of DPoint) From {start}
            Dim room = corner.DistanceTo(start), wide = Math.Max(0.5, Thickness / 2), deep = (frame.Inset + Math.Max(0.5, Thickness / 2)) * frame.N
            If room < 0.001 Then Return New List(Of DPoint) From {start}
            wide = Math.Min(wide, room)
            Dim notch = start + side * wide * frame.U
            Return New List(Of DPoint) From {notch, notch - deep, start - deep, start}
        End Function

        ' Ühel sirgel järjestikused lõigud üheks (seina külg jätkab põhiplaadi serva); edasi-tagasi käik sama sirge peal kaob.
        Private Shared Sub Straighten(outline As List(Of DraftCurve))
            Dim index = 0
            While index < outline.Count AndAlso outline.Count > 3
                Dim current = outline(index), other = outline((index + 1) Mod outline.Count)
                If Not current.IsArc AndAlso Not other.IsArc AndAlso Math.Abs(current.Heading(0).Dot(other.Heading(0))) > 0.99999999 AndAlso current.B.DistanceTo(other.A) < 0.001 AndAlso current.A.DistanceTo(other.B) > 0.0005 Then
                    outline(index) = DraftCurve.Line(current.A, other.B)
                    outline.RemoveAt((index + 1) Mod outline.Count)
                    If index >= outline.Count Then Exit While
                Else
                    index += 1
                End If
            End While
        End Sub

        Private Shared Function Crosses(outline As List(Of DraftCurve)) As Boolean
            For i = 0 To outline.Count - 1
                For j = i + 1 To outline.Count - 1
                    For Each spot In DraftGeometry.Crossings(outline(i), outline(j), 0.0001)
                        Dim shared_ = Function(curve As DraftCurve) spot.DistanceTo(curve.A) < 0.002 OrElse spot.DistanceTo(curve.B) < 0.002
                        If Not (shared_(outline(i)) AndAlso shared_(outline(j))) Then Return True
                        ' Ots võib kokku puutuda ainult naabriga.
                        If j <> i + 1 AndAlso Not (i = 0 AndAlso j = outline.Count - 1) Then Return True
                    Next
                Next
            Next
            Return False
        End Function

        Public Shared Function Segment(curve As DraftCurve) As DrawSegment
            If Not curve.IsArc Then Return DrawSegment.Line(curve.A.X, curve.A.Y, curve.B.X, curve.B.Y)
            If curve.Sweep >= 0 Then Return DrawSegment.Arc(curve.Center.X, curve.Center.Y, curve.Radius, curve.StartAngle, curve.StartAngle + curve.Sweep)
            Return DrawSegment.Arc(curve.Center.X, curve.Center.Y, curve.Radius, curve.StartAngle + curve.Sweep, curve.StartAngle)
        End Function

        ''' <summary>
        ''' Voldib keha ja kirjutab STEP-faili (tühi nimi: ei kirjuta). share alla 1: pooleldi volditud (lahti laotamise liikumine) – painde
        ''' tsooni laius jääb samaks, nurk on väiksem ja raadius selle võrra suurem. Viga tuleb InvalidDataException-ina.
        ''' </summary>
        Public Function Fold(fileName As String, Optional name As String = "leht", Optional share As Double = 1) As FoldedSheet
            Dim flat = Flatten()
            If flat.Problem <> "" Then Throw New InvalidDataException(flat.Problem)
            Dim round = Function(cut As List(Of DraftCurve)) cut.Count = 1 AndAlso cut(0).IsCircle
            ' Täisring kontuurina läheb kahe poolringina.
            Dim outer = flat.Outline.SelectMany(Function(curve) If(curve.IsCircle, {curve.Part(0, 0.5), curve.Part(0.5, 1)}, {curve}))
            Dim marks_ = flat.Marks.AsEnumerable()
            If share < 0.9999 Then
                marks_ = flat.Marks.Select(Function(mark)
                                               Dim radius = If(Double.IsNaN(mark.Radius), Thickness, mark.Radius)
                                               Dim zone = ZoneWide(mark), angle = Math.Max(0.5, mark.Angle * share)
                                               Return New DrawingBendMark With {.X1 = mark.X1, .Y1 = mark.Y1, .X2 = mark.X2, .Y2 = mark.Y2, .Up = mark.Up, .Length = mark.Length,
                                                   .Angle = angle, .Radius = zone / (angle * Math.PI / 180) - KFactor * Thickness}
                                           End Function)
            End If
            Dim result = BentSolidStep.Fold(fileName, name, outer.Select(AddressOf Segment), marks_, Thickness,
                                      flat.Cutouts.Where(round).Select(Function(cut) New FlatBlank.Hole With {.X = cut(0).Center.X, .Y = cut(0).Center.Y, .Diameter = 2 * cut(0).Radius}),
                                      flat.Cutouts.Where(Function(cut) Not round(cut)).Select(Function(cut) cut.Select(AddressOf Segment).ToList()), Root.X, Root.Y, KFactor)
            If fileName <> "" AndAlso share >= 0.9999 Then Remember(fileName)
            Return result
        End Function

        ''' <summary>Sama detail lahti laotatult: tasapinnaline plaat lahtilaotuse kontuuriga (samad koordinaadid).</summary>
        Public Function Unfolded() As SheetPart
            Dim flat = Flatten()
            If flat.Problem <> "" Then Throw New InvalidDataException(flat.Problem)
            Dim result As New SheetPart With {.Thickness = Thickness, .KFactor = KFactor, .Root = Root}
            result.Outline.AddRange(flat.Outline)
            result.Cutouts.AddRange(flat.Cutouts.Select(Function(cut) New Cutout With {.Curves = cut}))
            Return result
        End Function

        Private Function NextId() As Integer
            Return If(Flanges.Count = 0, 1, Flanges.Max(Function(wall) wall.Id) + 1)
        End Function

        ''' <summary>Millise seina küljes on lahtilaotuse punkt (0 = põhiplaat).</summary>
        Public Function OwnerAt(p As DPoint) As Integer
            Dim known = Frames()
            For Each wall In Enumerable.Reverse(Flanges)
                Dim frame = known(wall.Id)
                Dim along = (p - frame.P0).Dot(frame.U), out = (p - frame.P0).Dot(frame.N)
                Dim more = If(out > frame.Zone, 1.0, 0.0)
                If along >= -0.001 - more * frame.Before AndAlso along <= frame.Length + 0.001 + more * frame.After AndAlso out > 0.001 AndAlso out <= frame.Depth + 0.001 Then Return wall.Id
            Next
            Return 0
        End Function

        ''' <summary>Uus sein lahtilaotuse serva a → b külge (materjal vasakul). Tagastab uue detaili; sein on selle viimane.</summary>
        Public Function WithFlange(a As DPoint, b As DPoint, height As Double, angle As Double, radius As Double, up As Boolean, Optional fromStart As Double = 0, Optional fromEnd As Double = 0, Optional inside As Boolean = False) As SheetPart
            Dim result = Copy()
            Dim within = 0.5 * (a + b) + Math.Min(0.01, Thickness / 10) * (b - a).Unit().Left()
            Dim owner = OwnerAt(within)
            Dim wall As New Flange With {.Id = NextId(), .Parent = owner, .Height = height, .Angle = angle, .Radius = radius, .Up = up, .FromStart = fromStart, .FromEnd = fromEnd, .Inside = inside}
            If owner = 0 Then
                wall.A = New Anchor With {.U = a.X, .V = a.Y}
                wall.B = New Anchor With {.U = b.X, .V = b.Y}
            Else
                Dim frame = Frames()(owner)
                wall.A = frame.Anchored(a)
                wall.B = frame.Anchored(b)
            End If
            result.Flanges.Add(wall)
            Return result
        End Function

        ''' <summary>Seina oma teljed lahtilaotuses: U piki serva, N servast väljapoole; põhiplaadil X ja Y.</summary>
        Public Function AxesAt(p As DPoint) As (U As DPoint, N As DPoint)
            Dim owner = OwnerAt(p)
            If owner = 0 Then Return (New DPoint(1, 0), New DPoint(0, 1))
            Dim frame = Frames()(owner)
            Return (frame.U, frame.N)
        End Function

        ''' <summary>Ava järjekorranumber, mille kontuur läheb punktist p läbi (või mille sees p on); -1: ei ole.</summary>
        Public Function CutoutAt(p As DPoint) As Integer
            Dim known = Flatten().Cutouts
            For index = 0 To known.Count - 1
                If known(index).Any(Function(curve) curve.Distance(p) < 0.01) Then Return index
            Next
            For index = 0 To known.Count - 1
                Dim cut = known(index)
                If If(cut.Count = 1 AndAlso cut(0).IsCircle, cut(0).Center.DistanceTo(p) <= cut(0).Radius, DraftContours.Contains(cut, p)) Then Return index
            Next
            Return -1
        End Function

        Public Function WithoutCutout(index As Integer) As SheetPart
            If index < 0 OrElse index >= Cutouts.Count Then Return Nothing
            Dim result = Copy()
            result.Cutouts.RemoveAt(index)
            Return result
        End Function

        ''' <summary>Muudetud paksus, raadius või K-tegur kogu detailil; välismõõdud jäävad. radius Nothing: painete raadiused jäävad. Nothing: kontuur ei luba.</summary>
        Public Function Restocked(thickness As Double, kFactor As Double, radius As Double?) As SheetPart
            ' Kinnipressitud äärel (180°) on oma raadius: tööriista raadius teeks selle lahti.
            Dim keep = Function(index As Integer) If(Double.IsNaN(Marks(index).Radius), Me.Thickness, Marks(index).Radius)
            Dim result = Rebent(thickness, kFactor, Function(index) If(KeepsRadius(Marks(index).Angle, keep(index)), keep(index), If(radius, keep(index))))
            If result Is Nothing Then Return Nothing
            If radius.HasValue Then
                For Each wall In result.Flanges.Where(Function(one) Not KeepsRadius(one.Angle, one.Radius))
                    wall.Radius = radius.Value
                Next
            End If
            Return result
        End Function

        ''' <summary>1.44.1: paine, mille raadiust tööriist ega paneeli raadius ei muuda: kinnipressitud äär ja valtsitud (sammudega painutatud)
        ''' suur raadius detailil, kus on ka tavalisi paindeid. Kui kõik painded on suure raadiusega, on see detaili raadius ja muudetav.</summary>
        Public Function KeepsRadius(angle As Double, radius As Double) As Boolean
            If ClosedHem.IsHem(angle) Then Return True
            Dim limit = StepImport.SheetMetalModel.RolledRadiusFactor * Thickness
            If Not (radius > limit) Then Return False
            Return Marks.Any(Function(mark) Not ClosedHem.IsHem(mark.Angle) AndAlso Not (mark.Radius > limit)) OrElse
                Flanges.Any(Function(wall) Not ClosedHem.IsHem(wall.Angle) AndAlso Not (wall.Radius > limit))
        End Function

        Public Function Changed(id As Integer, change As Action(Of Flange)) As SheetPart
            Dim result = Copy()
            Dim wall = result.Flanges.FirstOrDefault(Function(one) one.Id = id)
            If wall Is Nothing Then Return Nothing
            change(wall)
            Return result
        End Function

        ''' <summary>Sein koos kõigega, mis selle küljes on, ära.</summary>
        Public Function Without(id As Integer) As SheetPart
            Dim result = Copy()
            Dim gone As New HashSet(Of Integer) From {id}
            For Each wall In result.Flanges
                If gone.Contains(wall.Parent) Then gone.Add(wall.Id)
            Next
            result.Flanges.RemoveAll(Function(wall) gone.Contains(wall.Id))
            result.Cutouts.RemoveAll(Function(cut) gone.Contains(cut.Owner))
            result.Corners.RemoveAll(Function(one) gone.Contains(one.Owner))
            Return result
        End Function

        ''' <summary>Ava lahtilaotuse koordinaatides; läheb selle seina külge, mille sees see on. problem: miks ei saanud.</summary>
        Public Function WithCutout(curves As IList(Of DraftCurve), ByRef problem As String) As SheetPart
            problem = ""
            Dim ordered = DraftContours.Ordered(curves)
            If ordered Is Nothing Then
                problem = "Kontuur ei ole kinni."
                Return Nothing
            End If
            Dim flat = Flatten()
            Dim points = ordered.SelectMany(Function(curve) curve.Outline(Math.PI / 12)).ToList()
            If points.Any(Function(p) Not DraftContours.Contains(flat.Outline, p)) OrElse
                flat.Outline.Any(Function(edge) ordered.Any(Function(curve) DraftGeometry.Crossings(edge, curve, 0.0001).Count > 0)) Then
                problem = "Ava peab jääma tervikuna plaadi sisse."
                Return Nothing
            End If
            Dim owner = OwnerAt(points(0))
            If points.Any(Function(p) OwnerAt(p) <> owner) Then
                problem = "Ava ei tohi ulatuda üle painde."
                Return Nothing
            End If
            Dim result = Copy()
            If flat.Marks.Any(Function(mark)
                                  Dim start As New DPoint(mark.X1, mark.Y1), u = (New DPoint(mark.X2, mark.Y2) - start).Unit(), zone = ZoneWide(mark)
                                  Return Overlaps(ordered, start - zone / 2 * u.Left(), u, u.Left(), start.DistanceTo(New DPoint(mark.X2, mark.Y2)), zone)
                              End Function) Then
                problem = "Ava ei tohi ulatuda painde alasse."
                Return Nothing
            End If
            If owner = 0 Then
                result.Cutouts.Add(New Cutout With {.Curves = ordered})
                Return result
            End If
            Dim frame = Frames()(owner)
            If points.Any(Function(p) (p - frame.P0).Dot(frame.N) < frame.Zone) Then
                problem = "Ava ei tohi ulatuda painde alasse."
                Return Nothing
            End If
            ' Raami koordinaatidesse: pöördteisendus.
            Dim back = DraftMove.Shift(-1.0 * frame.P0).Followed(DraftMove.Turn(New DPoint(0, 0), -frame.U.Angle))
            If frame.U.Cross(frame.N) < 0 Then back = back.Followed(DraftMove.Mirror(New DPoint(0, 0), New DPoint(1, 0)))
            back = back.Followed(DraftMove.Shift(New DPoint(0, -frame.Rise)))
            result.Cutouts.Add(New Cutout With {.Owner = owner, .Curves = ordered.Select(Function(curve) curve.Moved(back)).ToList()})
            Return result
        End Function

        ''' <summary>
        ''' Serva (paksuse külje) tõmbamine: põhiplaadil nihkub külg koos naabritega, seinal muutub kõrgus või laius. Positiivne = suuremaks.
        ''' Nothing: seda serva nii muuta ei saa.
        ''' </summary>
        Public Function Pulled(a As DPoint, b As DPoint, distance As Double) As SheetPart
            Dim u = (b - a).Unit(), n = -1.0 * u.Left()
            Dim owner = OwnerAt(0.5 * (a + b) + 0.005 * u.Left())
            If owner <> 0 Then
                Dim frame = Frames()(owner)
                If n.Dot(frame.N) > 0.999 Then Return Changed(owner, Sub(wall) wall.Height += distance)
                If n.Dot(frame.U) < -0.999 Then Return Changed(owner, Sub(wall) wall.FromStart -= distance)
                If n.Dot(frame.U) > 0.999 Then Return Changed(owner, Sub(wall) wall.FromEnd -= distance)
                Return Nothing
            End If
            Dim index = Outline.FindIndex(Function(curve) Not curve.IsArc AndAlso Math.Abs(curve.Heading(0).Dot(u)) > 0.999999 AndAlso curve.Covers(0.5 * (a + b), 0.001))
            If index < 0 Then Return Nothing
            Dim side = Outline(index), before = Outline((index + Outline.Count - 1) Mod Outline.Count), after = Outline((index + 1) Mod Outline.Count)
            If before.IsArc OrElse after.IsArc Then Return Nothing
            Dim moved = side.Offset(-distance)
            Dim first = DraftGeometry.SupportCrossings(before, moved), last = DraftGeometry.SupportCrossings(after, moved)
            If first.Count <> 1 OrElse last.Count <> 1 OrElse (last(0) - first(0)).Dot(u) <= 0.01 Then Return Nothing
            If (first(0) - before.A).Dot(before.Heading(0)) <= 0.01 OrElse (after.B - last(0)).Dot(after.Heading(0)) <= 0.01 Then Return Nothing
            Dim result = Copy()
            result.Outline(index) = DraftCurve.Line(first(0), last(0))
            result.Outline((index + Outline.Count - 1) Mod Outline.Count) = DraftCurve.Line(before.A, first(0))
            result.Outline((index + 1) Mod Outline.Count) = DraftCurve.Line(last(0), after.B)
            ' Selle külje ja naaberkülgede küljes olevad seinad liiguvad kaasa.
            For Each wall In result.Flanges.Where(Function(one) one.Parent = 0)
                Dim shift = Function(spot As Anchor) As Anchor
                                Dim p As New DPoint(spot.U, spot.V)
                                If p.DistanceTo(side.A) < 0.001 Then p = first(0) Else If p.DistanceTo(side.B) < 0.001 Then p = last(0) Else If side.Covers(p, 0.001) Then p = p + distance * n
                                Return New Anchor With {.U = p.X, .V = p.Y}
                            End Function
                wall.A = shift(wall.A)
                wall.B = shift(wall.B)
            Next
            For Each one In result.Corners.Where(Function(corner) corner.Owner = 0)
                Dim p As New DPoint(one.Spot.U, one.Spot.V)
                If p.DistanceTo(side.A) < 0.001 Then p = first(0) Else If p.DistanceTo(side.B) < 0.001 Then p = last(0)
                one.Spot = New Anchor With {.U = p.X, .V = p.Y}
            Next
            If Not DraftContours.Contains(result.Outline, result.Root) Then result.Root = InnerSpot(result.Outline)
            Return result
        End Function
    End Class
End Namespace
