Imports System.Globalization
Imports DxfSorter.Bending

Namespace StepImport

    ' Lahtilaotuse tipp; Bulge kehtib lõigule sellest tipust järgmiseni (DXF-i tähenduses: tan(kaarenurk/4), + = vastupäeva).
    Public Structure FlatVertex
        Public ReadOnly X As Double
        Public ReadOnly Y As Double
        Public ReadOnly Bulge As Double
        Public Sub New(x As Double, y As Double, Optional bulge As Double = 0)
            Me.X = x : Me.Y = y : Me.Bulge = bulge
        End Sub
    End Structure

    ' Suletud kontuur.
    Public Class FlatLoop
        Public ReadOnly Property Vertices As New List(Of FlatVertex)

        ' Punktid kaared sirglõikudeks jaotatuna (viimane punkt ei korda esimest).
        Public Function ToPoints(Optional tolerance As Double = 0.01) As List(Of FlatVertex)
            Dim result As New List(Of FlatVertex)
            For i = 0 To Vertices.Count - 1
                Dim a = Vertices(i), b = Vertices((i + 1) Mod Vertices.Count)
                result.Add(New FlatVertex(a.X, a.Y))
                If Math.Abs(a.Bulge) < 0.000000001 Then Continue For
                Dim sweep = 4 * Math.Atan(a.Bulge)
                Dim chord = Math.Sqrt((b.X - a.X) ^ 2 + (b.Y - a.Y) ^ 2)
                If chord < 0.000000001 Then Continue For
                Dim radius = chord / (2 * Math.Abs(Math.Sin(sweep / 2)))
                ' Keskpunkt: kõõlu keskelt risti, kaugus r·cos(sweep/2).
                Dim h = radius * Math.Cos(sweep / 2) * Math.Sign(a.Bulge)
                Dim cx = (a.X + b.X) / 2 - (b.Y - a.Y) / chord * h, cy = (a.Y + b.Y) / 2 + (b.X - a.X) / chord * h
                Dim start = Math.Atan2(a.Y - cy, a.X - cx)
                Dim stepAngle = If(radius <= tolerance, Math.PI / 4, 2 * Math.Acos(Math.Max(0, 1 - tolerance / radius)))
                Dim n = Math.Max(2, Math.Min(720, CInt(Math.Ceiling(Math.Abs(sweep) / Math.Max(stepAngle, 0.001)))))
                For k = 1 To n - 1
                    result.Add(New FlatVertex(cx + radius * Math.Cos(start + sweep * k / n), cy + radius * Math.Sin(start + sweep * k / n)))
                Next
            Next
            Return result
        End Function

        ' Pindala märgiga (+ = vastupäeva).
        Public Function SignedArea() As Double
            Dim pts = ToPoints(0.01)
            Dim sum = 0.0
            For i = 0 To pts.Count - 1
                Dim a = pts(i), b = pts((i + 1) Mod pts.Count)
                sum += a.X * b.Y - b.X * a.Y
            Next
            Return sum / 2
        End Function
    End Class

    ' Ühe tahu (ääre või painderiba) kontuurid lahtilaotuses.
    Public Class FlatFace
        Public Property Outer As FlatLoop
        Public ReadOnly Property Holes As New List(Of FlatLoop)
        Public Property IsBendStrip As Boolean
        ' Ääre või painde järjekorranumber mudelis.
        Public Property SourceIndex As Integer
    End Class

    Public Class FlatBendLine
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        ' Kraadides, kõrvalekalle sirgest.
        Public Property Angle As Double
        Public Property Up As Boolean
        Public Property Radius As Double
        ' Painderiba laius lahtilaotuses (neutraalkiu pikkus).
        Public Property Allowance As Double
        Public Property BendIndex As Integer
        Public Property StepNumber As Integer
        ' Sammu järjenumber vaadatuna painde mudeli esimeselt küljelt.
        Public Property SourceStepNumber As Integer
        Public Property IsRolled As Boolean
        Public ReadOnly Property Length As Double
            Get
                Return Math.Sqrt((X2 - X1) ^ 2 + (Y2 - Y1) ^ 2)
            End Get
        End Property
    End Class

    ' Lahtilaotus: IsMerged = True → Contours on üks väliskontuur ja Holes selle avad; False → iga tahu (äär, painderiba) kontuur eraldi.
    Public Class FlatPattern
        Public Property Thickness As Double
        Public ReadOnly Property Contours As New List(Of FlatLoop)
        Public ReadOnly Property Holes As New List(Of FlatLoop)
        Public ReadOnly Property BendLines As New List(Of FlatBendLine)
        Friend Property StepMarkings As List(Of FlatBendLine)
        Public ReadOnly Property MarkingLines As IReadOnlyList(Of FlatBendLine)
            Get
                Return If(StepMarkings, BendLines)
            End Get
        End Property
        Public ReadOnly Property Faces As New List(Of FlatFace)
        Public Property IsMerged As Boolean
        Public ReadOnly Property Warnings As New List(Of String)
        Public Property MinX As Double
        Public Property MinY As Double
        Public Property MaxX As Double
        Public Property MaxY As Double
        Public ReadOnly Property Width As Double
            Get
                Return MaxX - MinX
            End Get
        End Property
        Public ReadOnly Property Height As Double
            Get
                Return MaxY - MinY
            End Get
        End Property
    End Class

    ' Profiil painde kontrolli jaoks: ääred välismõõtudes (teravnurgani), paindenurk sirgest ja suund.
    Public Class SheetProfile
        Public ReadOnly Property Flanges As New List(Of BendFlange)
        Public ReadOnly Property BendReferences As New List(Of (BendIndex As Integer, SourceStep As Integer))
        ' Detaili ulatus piki painde telge.
        Public Property Width As Double
        Public Property Thickness As Double
        Public Property InnerRadii As Double() = Array.Empty(Of Double)()
        ' False: väljalõiked või kaldservad; mõõdud on suurima ulatuse järgi.
        Public Property IsConstantSection As Boolean = True
        ' Mitu valtsitud osa (suur raadius) on jagatud sammudeks; 0 = ei ole.
        Public Property RolledBends As Integer
        ''' <summary>1.41.0: True, kui suunad on mudeliga võrreldes vahetatud (STEP: enamus paindeid oli "alla"; joonis: põhipind on joonise alumine pool): profiili pealmine pool on mudeli alumine.</summary>
        Public Property IsTurned As Boolean
        Public ReadOnly Property Warnings As New List(Of String)
    End Class

    Public Module Unfolder

        Private Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.InvariantCulture)
        End Function

        ' Painderiba laius k-teguriga: β·(ri + k·t).
        Public Function KFactorAllowance(thickness As Double, kFactor As Double) As Func(Of Double, Double, Double)
            Return Function(angle, radius) angle * Math.PI / 180 * (radius + kFactor * thickness)
        End Function

        ' Valtsitud osa (suur raadius) painutatuna n võrdse sammuga: n·(2·(ri + t)·tan(β/2n) − BD sammu kohta), nagu BySofti raadiuspaine.
        Public Function BumpAllowance(angle As Double, radius As Double, thickness As Double, steps As Integer, deductionPerStep As Double) As Double
            Dim n = Math.Max(1, steps)
            Return n * (2 * (radius + thickness) * Math.Tan(angle / n * Math.PI / 360) - deductionPerStep)
        End Function

        ' Painderiba laius töökoja mahaarvamisest: BA = 2·(ri + t)·tan(β/2) − BD(β, ri).
        Public Function DeductionAllowance(thickness As Double, deduction As Func(Of Double, Double, Double)) As Func(Of Double, Double, Double)
            Return Function(angle, radius) 2 * (radius + thickness) * Math.Tan(angle * Math.PI / 360) - deduction(angle, radius)
        End Function

#Region "Profiil"
        ' Profiilirežiim: kõik painde teljed paralleelsed ja ääred ühes reas. Tagastab Nothing ja põhjuse, kui detail ei ole profiil.
        ' rolledSteps (nurk, siseraadius → sammude arv): valtsitud osa asendatakse n võrdse väikese paindega, nagu töökojas sammudena painutades
        ' (välismõõtudes hulknurk ümber välise kaare: sammu külg 2·(ri + t)·tan(β/2n)). Nothing = valtsitud osaga detail ei ole profiil.
        Public Function TryProfile(model As SheetMetalModel, ByRef reason As String, Optional rolledSteps As Func(Of Double, Double, Integer) = Nothing) As SheetProfile
            reason = Nothing
            If model.Bends.Count = 0 Then reason = "Detailil ei ole paindeid." : Return Nothing
            If model.HasRolledBends AndAlso rolledSteps Is Nothing Then reason = "Detailil on suure raadiusega valtsitud osa; seda ei saa käsitleda ühe paindena." : Return Nothing
            Dim stepCounts As New Dictionary(Of SheetBend, Integer)
            For Each bend In model.Bends.Where(Function(b) b.IsRolled)
                Dim count = StepBending.RolledStepCount(bend.Angle, rolledSteps(bend.Angle, bend.InnerRadius))
                If count = 1 Then reason = "Valtsitud osa nurk on alla 2° ja seda ei saa jagada vähemalt 1° sammudeks." : Return Nothing
                stepCounts.Add(bend, count)
            Next
            Dim stepsOf = Function(b As SheetBend) If(b IsNot Nothing AndAlso b.IsRolled, stepCounts(b), 1)
            Dim axis = model.Bends(0).AxisDirection
            If model.Bends.Any(Function(b) Math.Abs(b.AxisDirection.Dot(axis)) < 0.99999) Then reason = "Painde teljed ei ole paralleelsed." : Return Nothing
            ' Vaba servaga lõppev paine on lubatud ainult sammudeks jagatud valtsitud osal (kaar ulatub detaili servani).
            If model.Bends.Any(Function(b) b.Sides.Any(Function(s) s.Flanges.Count = 0) AndAlso stepsOf(b) = 1) Then reason = "Paine lõpeb vaba servaga (äär puudub)." : Return Nothing
            If model.Bends.Any(Function(b) ClosedHem.IsHem(b.Angle)) Then reason = "detailil on kinnipressitud tagasipööre (180°)." : Return Nothing
            If model.Bends.Any(Function(b) b.Angle < 1 OrElse b.Angle > 179) Then reason = "Paindenurk on väljaspool vahemikku 1…179°." : Return Nothing
            ' Sõlm = samal tasapinnal ja sama painde samal küljel olevad ääred.
            Dim node As New Dictionary(Of SheetFlange, List(Of SheetFlange))
            For Each f In model.Flanges
                node(f) = New List(Of SheetFlange) From {f}
            Next
            For Each b In model.Bends
                For Each side In b.Sides
                    For Each f In side.Flanges.Skip(1)
                        Dim target = node(side.Flanges(0)), absorbed = node(f)
                        If target Is absorbed Then Continue For
                        target.AddRange(absorbed)
                        For Each x In absorbed
                            node(x) = target
                        Next
                    Next
                Next
            Next
            ' Vaba serv = tühi sõlm (sirget osa ei ole).
            Dim freeNode As New Dictionary(Of BendSide, List(Of SheetFlange))
            Dim freeBend As New Dictionary(Of List(Of SheetFlange), SheetBend)
            For Each b In model.Bends
                For Each side In b.Sides
                    If side.Flanges.Count = 0 Then
                        Dim empty As New List(Of SheetFlange)
                        freeNode(side) = empty
                        freeBend(empty) = b
                    End If
                Next
            Next
            Dim nodeOfSide = Function(side As BendSide) If(side.Flanges.Count = 0, freeNode(side), node(side.Flanges(0)))
            Dim nodes = node.Values.Distinct().Concat(freeBend.Keys).ToList()
            Dim bendsOf = Function(n As List(Of SheetFlange)) If(n.Count = 0, New List(Of SheetBend) From {freeBend(n)}, n.SelectMany(Function(f) f.Bends).Distinct().ToList())
            If nodes.Count <> model.Bends.Count + 1 OrElse nodes.Any(Function(n) bendsOf(n).Count > 2 OrElse bendsOf(n).Count = 0) Then reason = "Ääred ei moodusta ühte rida (hargnev või mitmes suunas painutatud detail)." : Return Nothing
            Dim current = nodes.Where(Function(n) bendsOf(n).Count = 1).OrderBy(Function(n) If(n.Count = 0, Integer.MaxValue, n.Min(Function(f) f.Index))).FirstOrDefault()
            If current Is Nothing Then reason = "Äärte rida on suletud." : Return Nothing
            Dim t = model.Thickness
            Dim profile As New SheetProfile With {.Thickness = t}
            Dim radii As New List(Of Double)
            Dim previous As SheetBend = Nothing
            Dim ups = 0, extraFlanges = 0
            Dim minS = Double.MaxValue, maxS = Double.MinValue
            For Each face In model.SkinFaces
                For Each use In face.AllUses()
                    For Each p In {use.StartPoint, use.PointAt(0.5)}
                        Dim s = p.Dot(axis)
                        minS = Math.Min(minS, s) : maxS = Math.Max(maxS, s)
                    Next
                Next
            Next
            profile.Width = maxS - minS
            For count = 1 To nodes.Count
                Dim bends = bendsOf(current)
                Dim nextBend = bends.FirstOrDefault(Function(b) b IsNot previous)
                ' Sirge osa ulatus risti teljega; puutujajooned on painde külgedel. Tühjal sõlmel (vaba serv) sirget osa ei ole.
                Dim lo = 0.0, hi = 0.0, constant = True
                Dim values As New List(Of Double)
                Dim across = If(current.Count = 0, axis, axis.Cross(current(0).Normal).Unit())
                If current.Count > 0 Then
                    lo = Double.MaxValue : hi = Double.MinValue
                End If
                For Each f In current
                    For Each use In f.Face.Loops.Where(Function(l) l.IsOuter).SelectMany(Function(l) l.Uses)
                        For Each p In use.Sample(0.2)
                            Dim c = p.Dot(across)
                            values.Add(c)
                            lo = Math.Min(lo, c) : hi = Math.Max(hi, c)
                        Next
                    Next
                Next
                If values.Any(Function(c) c - lo > 0.05 AndAlso hi - c > 0.05) OrElse current.Any(Function(f) f.Face.Loops.Count > 1) Then constant = False
                Dim length = hi - lo
                For Each b In {previous, nextBend}
                    If b IsNot Nothing Then length += (b.InnerRadius + t) * Math.Tan(b.Angle / stepsOf(b) * Math.PI / 360)
                Next
                If Not constant Then profile.IsConstantSection = False
                Dim flange As New BendFlange With {.Length = length}
                Dim steps = stepsOf(nextBend)
                If nextBend IsNot Nothing Then
                    Dim followsSource = nodeOfSide(nextBend.Sides(0)) Is current
                    For k = 1 To steps
                        profile.BendReferences.Add((nextBend.Index, If(steps = 1, 0, If(followsSource, k, steps + 1 - k))))
                    Next
                    flange.BendAngle = nextBend.Angle / steps
                    flange.Up = nextBend.Up
                    If nextBend.Up Then ups += 1
                    radii.Add(nextBend.InnerRadius)
                End If
                profile.Flanges.Add(flange)
                If steps > 1 Then
                    ' Valtsitud osa: n − 1 vahekülge, igaühe järel sama väike paine.
                    profile.RolledBends += 1
                    extraFlanges += steps - 1
                    For k = 2 To steps
                        profile.Flanges.Add(New BendFlange With {.Length = 2 * (nextBend.InnerRadius + t) * Math.Tan(nextBend.Angle / steps * Math.PI / 360), .BendAngle = nextBend.Angle / steps, .Up = nextBend.Up})
                        radii.Add(nextBend.InnerRadius)
                    Next
                End If
                If nextBend Is Nothing Then Exit For
                Dim nextNode = nextBend.Sides.Select(Function(s) nodeOfSide(s)).FirstOrDefault(Function(n) n IsNot current)
                If nextNode Is Nothing Then reason = "Paine ühendab ääre iseendaga." : Return Nothing
                previous = nextBend
                current = nextNode
            Next
            If profile.Flanges.Count <> nodes.Count + extraFlanges Then reason = "Äärte rida on katkenud." : Return Nothing
            ' STEP-is on suund suhteline: enamus paindeid loetakse "üles". Joonisest tehtud mudelil on suunad kirjas (1.43.0): tabel on siis
            ' sama pidi kui joonis – enne näitas see enamuse järgi pööratult vastupidiseid suundi kui joonis ja selle painete tabel.
            Dim drawn = Bending.SheetSkins.DrawingSide(model)
            If If(drawn = 0, ups * 2 < model.Bends.Count, drawn < 0) Then
                profile.IsTurned = True
                For i = 0 To profile.Flanges.Count - 2
                    profile.Flanges(i).Up = Not profile.Flanges(i).Up
                Next
            End If
            profile.InnerRadii = radii.ToArray()
            If Not profile.IsConstantSection Then profile.Warnings.Add("Ristlõige ei ole kogu laiuses ühesugune (avad, väljalõiked või kaldservad); äärte mõõdud on suurima ulatuse järgi.")
            If profile.RolledBends > 0 Then profile.Warnings.Add("Suure raadiusega osa on jagatud väikesteks painutussammudeks; pinnalaotus sõltub sammude arvust. Kontrolli proovitükiga.")
            profile.Warnings.AddRange(model.Warnings)
            Return profile
        End Function
#End Region

#Region "Üldine lahtilaotus"
        Private Structure P2
            Public ReadOnly X As Double
            Public ReadOnly Y As Double
            Public Sub New(x As Double, y As Double)
                Me.X = x : Me.Y = y
            End Sub
        End Structure

        Private Class Segment
            Public A As P2
            Public B As P2
            Public Bulge As Double
            Public Edge As BrepEdge
        End Class

        ' Ääre tasapinna kujutus lahtilaotusse: (T + ((p − O)·U, (p − O)·V)).
        Private Class Placement
            Public O As V3
            Public U As V3
            Public V As V3
            Public Tx As Double
            Public Ty As Double
            Public Function Map(p As V3) As P2
                Dim d = p - O
                Return New P2(Tx + d.Dot(U), Ty + d.Dot(V))
            End Function
        End Class

        ' Painderiba kujutus: piki telge s, risti θ/β·BA.
        Private Class Strip
            Public Bend As SheetBend
            Public NearIndex As Integer
            Public Origin As P2
            Public Ax As Double, Ay As Double
            Public Dx As Double, Dy As Double
            Public Allowance As Double
            Public Function Map(p As V3) As P2
                Dim total = Bend.Angle * Math.PI / 180
                Dim theta = Bend.AngleOf(p)
                If NearIndex = 1 Then theta = total - theta
                Return At(Bend.AxialOf(p), If(total < 0.000000001, 0, theta / total))
            End Function
            Public Function At(s As Double, fraction As Double) As P2
                Return New P2(Origin.X + Ax * s + Dx * fraction * Allowance, Origin.Y + Ay * s + Dy * fraction * Allowance)
            End Function
        End Class

        ' Üldrežiim: äärte graaf laotatakse suurimast äärest alates tasapinnale. allowance(paindenurk °, siseraadius) = painderiba laius
        ' (neutraalkiu pikkus); töökoja mahaarvamise jaoks vt DeductionAllowance.
        Public Function Unfold(model As SheetMetalModel, allowance As Func(Of Double, Double, Double),
                               Optional bendSteps As Func(Of Double, Double, Integer) = Nothing) As FlatPattern
            If model Is Nothing OrElse model.Flanges.Count = 0 Then Throw New SheetMetalException(SheetMetalFailure.NotSheetMetal, "Lehtdetailil ei ole ääri.")
            If allowance Is Nothing Then Throw New ArgumentNullException(NameOf(allowance))
            Dim pattern As New FlatPattern With {.Thickness = model.Thickness, .StepMarkings = If(bendSteps Is Nothing, Nothing, New List(Of FlatBendLine))}
            pattern.Warnings.AddRange(model.Warnings)
            Dim root = model.Flanges.OrderByDescending(Function(f) f.Area).First()
            Dim placed As New Dictionary(Of SheetFlange, Placement)
            Dim rootU = root.Face.Frame.X
            placed(root) = New Placement With {.O = root.Face.Frame.Origin, .U = rootU, .V = root.Normal.Cross(rootU)}
            Dim strips As New List(Of Strip)
            Dim done As New HashSet(Of SheetBend)
            Dim queue As New Queue(Of SheetFlange)
            queue.Enqueue(root)
            While queue.Count > 0
                Dim flange = queue.Dequeue()
                Dim place = placed(flange)
                For Each bend In flange.Bends
                    If Not done.Add(bend) Then Continue For
                    Dim i = If(bend.Sides(0).Flanges.Contains(flange), 0, 1)
                    Dim width = allowance(bend.Angle, bend.InnerRadius)
                    If Not Double.IsFinite(width) OrElse width < 0 Then Throw New ArgumentException("Painde " & (bend.Index + 1).ToString(CultureInfo.InvariantCulture) & " (" & Fmt(bend.Angle) & "°, R" & Fmt(bend.InnerRadius) & "): valitud tööriistade mahaarvamine on selle siseraadiuse jaoks liiga suur (painderiba laius " & Fmt(width) & " mm). Vali väiksema raadiusega tempel või kitsam matriits või kontrolli mudeli siseraadiust.")
                    Dim a = bend.AxisDirection, turn = If(i = 0, bend.Turn, -bend.Turn)
                    Dim nearRadial = bend.Sides(i).Radial, farRadial = bend.Sides(1 - i).Radial
                    Dim nearPoint = bend.AxisPoint + nearRadial * bend.SurfaceRadius, farPoint = bend.AxisPoint + farRadial * bend.SurfaceRadius
                    ' Suund ääre tasapinnas paindesse sisse ja kaugemas ääres paindest välja (sama pöörde puutuja).
                    Dim into = a.Cross(nearRadial) * turn, outward = a.Cross(farRadial) * turn
                    Dim strip As New Strip With {.Bend = bend, .NearIndex = i, .Origin = place.Map(nearPoint), .Ax = a.Dot(place.U), .Ay = a.Dot(place.V), .Dx = into.Dot(place.U), .Dy = into.Dot(place.V), .Allowance = width}
                    strips.Add(strip)
                    Dim far As New Placement With {.O = farPoint, .U = a * strip.Ax + outward * strip.Dx, .V = a * strip.Ay + outward * strip.Dy, .Tx = strip.Origin.X + strip.Dx * width, .Ty = strip.Origin.Y + strip.Dy * width}
                    For side = 0 To 1
                        Dim target = If(side = i, place, far)
                        For Each other In bend.Sides(side).Flanges
                            Dim existing As Placement = Nothing
                            If Not placed.TryGetValue(other, existing) Then
                                ' Kaitse: äär peab jääma sama pool üles (muidu ei vasta silindri küljed äärte tasapindadele).
                                If target.U.Cross(target.V).Dot(other.Normal) < 0.99 Then Throw New SheetMetalException(SheetMetalFailure.Unsupported, "Painde " & (bend.Index + 1).ToString(CultureInfo.InvariantCulture) & " küljed ei vasta äärte tasapindadele; detaili ei osata lahti laotada.")
                                placed(other) = target
                                queue.Enqueue(other)
                            ElseIf existing IsNot target Then
                                ' Tsükkel: teine tee peab andma sama asukoha.
                                For Each use In other.Face.Loops(0).Uses.Take(3)
                                    Dim p1 = existing.Map(use.StartPoint), p2 = target.Map(use.StartPoint)
                                    If Math.Abs(p1.X - p2.X) > 0.05 OrElse Math.Abs(p1.Y - p2.Y) > 0.05 Then Throw New SheetMetalException(SheetMetalFailure.Cycle, "Äärte graaf on suletud ringiga (kinnine karp või toru): lahtilaotus ei sulgu. Detail tuleb enne ühest nurgast lahti lõigata.")
                                Next
                            End If
                        Next
                    Next
                Next
            End While
            Dim missing = model.Flanges.Where(Function(f) Not placed.ContainsKey(f)).Count()
            If missing > 0 Then pattern.Warnings.Add(missing.ToString(CultureInfo.InvariantCulture) & " äärt ei ole paindega põhiosa küljes ja jäi lahtilaotusest välja.")

            ' Tahkude kontuurid lahtilaotuses.
            Dim placedFaces As New HashSet(Of BrepFace)(placed.Keys.Select(Function(f) f.Face))
            For Each strip In strips
                For Each face In strip.Bend.Faces
                    placedFaces.Add(face)
                Next
            Next
            Dim all As New List(Of Segment)
            For Each flange In model.Flanges.Where(Function(f) placed.ContainsKey(f))
                Dim place = placed(flange)
                Dim normal2 = place.U.Cross(place.V)
                all.AddRange(AddFace(pattern, flange.Face, False, flange.Index, Function(use) FlangeSegments(use, place, normal2)))
            Next
            For Each strip In strips
                Dim current = strip
                Dim own As New List(Of Segment)
                For Each face In strip.Bend.Faces
                    own.AddRange(AddFace(pattern, face, True, strip.Bend.Index, Function(use) StripSegments(use, current)))
                Next
                all.AddRange(own)
                AddBendLines(pattern.BendLines, strip, own, 0.5, 1, 0)
                If bendSteps IsNot Nothing Then
                    Dim count = If(strip.Bend.IsRolled, bendSteps(strip.Bend.Angle, strip.Bend.InnerRadius), 1)
                    For index = 0 To count - 1
                        AddBendLines(pattern.StepMarkings, strip, own, (index + 0.5) / count, count, index + 1)
                    Next
                End If
            Next
            ' Ühendamine: kahe laotatud tahu ühine serv jääb detaili sisse ja kaob; ülejäänud lõigud liidetakse kontuurideks.
            Dim loops = Stitch(all.Where(Function(s) Not (s.Edge.Faces.Count = 2 AndAlso placedFaces.Contains(s.Edge.Faces(0)) AndAlso placedFaces.Contains(s.Edge.Faces(1)))).ToList())
            Dim outers = If(loops Is Nothing, Nothing, loops.Where(Function(l) l.SignedArea() > 0).ToList())
            If outers IsNot Nothing AndAlso outers.Count = 1 Then
                pattern.IsMerged = True
                pattern.Contours.Add(outers(0))
                pattern.Holes.AddRange(loops.Where(Function(l) l IsNot outers(0)))
            Else
                pattern.IsMerged = False
                pattern.Warnings.Add("Tahkude kontuure ei õnnestunud üheks väliskontuuriks liita; väljund on tahkude kaupa (ääred ja painderibad eraldi).")
                For Each face In pattern.Faces
                    pattern.Contours.Add(face.Outer)
                    pattern.Holes.AddRange(face.Holes)
                Next
            End If
            ' 1.13.36: ümardatud lõikeservadega mudel (SheetMetalModel.EdgeBreak) – lehe pinna tahud lõpevad ümarduse alguses, nii et
            ' kontuur nihutatakse ümarduse raadiuse võrra materjalist välja (väliskontuur kasvab, avad kahanevad) ja paindejooned pikenevad.
            If model.EdgeBreak > 0 AndAlso pattern.IsMerged Then
                Dim gaps = 0
                For Each contour In pattern.Contours.Concat(pattern.Holes)
                    GrowLoop(contour, model.EdgeBreak, gaps)
                Next
                For Each line In pattern.BendLines.Concat(If(pattern.StepMarkings, New List(Of FlatBendLine))).Distinct()
                    Dim length = line.Length
                    If length < 0.000001 Then Continue For
                    Dim ux = (line.X2 - line.X1) / length * model.EdgeBreak, uy = (line.Y2 - line.Y1) / length * model.EdgeBreak
                    line.X1 -= ux : line.Y1 -= uy : line.X2 += ux : line.Y2 += uy
                Next
                If gaps > 0 Then pattern.Warnings.Add("Servamurde tagasiarvestamisel jäi " & gaps.ToString(CultureInfo.InvariantCulture) & " nurka sirglõiguga ühendatuks (kaar ja sirge ei kohtu puutujana): kontrolli neid nurki.")
            ElseIf model.EdgeBreak > 0 Then
                pattern.Warnings.Add("Servamurret (R" & Fmt(model.EdgeBreak) & ") ei saanud tagasi arvestada, sest kontuuri ei õnnestunud üheks liita: mõõdud on igast servast " & Fmt(model.EdgeBreak) & " mm väiksemad.")
            End If
            pattern.MinX = Double.MaxValue : pattern.MinY = Double.MaxValue : pattern.MaxX = Double.MinValue : pattern.MaxY = Double.MinValue
            For Each contour In pattern.Contours
                For Each p In contour.ToPoints(0.01)
                    pattern.MinX = Math.Min(pattern.MinX, p.X) : pattern.MaxX = Math.Max(pattern.MaxX, p.X)
                    pattern.MinY = Math.Min(pattern.MinY, p.Y) : pattern.MaxY = Math.Max(pattern.MaxY, p.Y)
                Next
            Next
            Return pattern
        End Function

        ' Kontuuri nihe materjalist välja (liikumissuunast paremale: väliskontuur on vastupäeva ja avad päripäeva, materjal on alati vasakul).
        ' Sirge nihkub risti, kaar jääb samakeskseks (raadius ± offset); kaks sirget lõigatakse uues nurgas, muu mittepuutuv ühendus
        ' saab sirglõigu ja loetakse kokku (gaps).
        Private Sub GrowLoop(target As FlatLoop, offset As Double, ByRef gaps As Integer)
            Dim source = target.Vertices.ToList()
            Dim count = source.Count
            If count < 2 Then Return
            Dim sx(count - 1) As Double, sy(count - 1) As Double, ex(count - 1) As Double, ey(count - 1) As Double
            Dim isLine(count - 1) As Boolean, bridge(count - 1) As Boolean
            For i = 0 To count - 1
                Dim a = source(i), b = source((i + 1) Mod count)
                Dim chord = Math.Sqrt((b.X - a.X) ^ 2 + (b.Y - a.Y) ^ 2)
                isLine(i) = Math.Abs(a.Bulge) < 0.000000001 OrElse chord < 0.000000001
                If isLine(i) Then
                    Dim nx = If(chord < 0.000000001, 0.0, (b.Y - a.Y) / chord), ny = If(chord < 0.000000001, 0.0, -(b.X - a.X) / chord)
                    sx(i) = a.X + nx * offset : sy(i) = a.Y + ny * offset : ex(i) = b.X + nx * offset : ey(i) = b.Y + ny * offset
                Else
                    Dim sweep = 4 * Math.Atan(a.Bulge)
                    Dim radius = chord / (2 * Math.Abs(Math.Sin(sweep / 2)))
                    Dim h = radius * Math.Cos(sweep / 2) * Math.Sign(a.Bulge)
                    Dim cx = (a.X + b.X) / 2 - (b.Y - a.Y) / chord * h, cy = (a.Y + b.Y) / 2 + (b.X - a.X) / chord * h
                    Dim scale = Math.Max(0.0, radius + offset * Math.Sign(a.Bulge)) / radius
                    sx(i) = cx + (a.X - cx) * scale : sy(i) = cy + (a.Y - cy) * scale : ex(i) = cx + (b.X - cx) * scale : ey(i) = cy + (b.Y - cy) * scale
                End If
            Next
            For i = 0 To count - 1
                Dim k = (i + 1) Mod count
                Dim gap = Math.Sqrt((ex(i) - sx(k)) ^ 2 + (ey(i) - sy(k)) ^ 2)
                If gap < 0.000001 Then Continue For
                If isLine(i) AndAlso isLine(k) Then
                    Dim d1x = ex(i) - sx(i), d1y = ey(i) - sy(i), d2x = ex(k) - sx(k), d2y = ey(k) - sy(k)
                    Dim cross = d1x * d2y - d1y * d2x
                    If Math.Abs(cross) > 0.000000001 Then
                        Dim s = ((sx(k) - sx(i)) * d2y - (sy(k) - sy(i)) * d2x) / cross
                        Dim px = sx(i) + d1x * s, py = sy(i) + d1y * s
                        ex(i) = px : ey(i) = py : sx(k) = px : sy(k) = py
                        Continue For
                    End If
                End If
                bridge(i) = True
                If gap > 0.01 Then gaps += 1
            Next
            target.Vertices.Clear()
            For i = 0 To count - 1
                target.Vertices.Add(New FlatVertex(sx(i), sy(i), If(isLine(i), 0.0, source(i).Bulge)))
                If bridge(i) Then target.Vertices.Add(New FlatVertex(ex(i), ey(i)))
            Next
        End Sub

        ' Tahu kontuurid lõikudena; välimine pööratakse vastupäeva, avad päripäeva. Tagastab kõik lõigud ühendamiseks.
        Private Function AddFace(pattern As FlatPattern, face As BrepFace, isStrip As Boolean, index As Integer, convert As Func(Of BrepEdgeUse, List(Of Segment))) As List(Of Segment)
            Dim result As New List(Of Segment)
            Dim flat As New FlatFace With {.IsBendStrip = isStrip, .SourceIndex = index}
            For Each l In face.Loops.OrderByDescending(Function(x) x.IsOuter)
                Dim segments As New List(Of Segment)
                For Each use In l.Uses
                    segments.AddRange(convert(use))
                Next
                segments = segments.Where(Function(s) Math.Abs(s.A.X - s.B.X) > 0.0000001 OrElse Math.Abs(s.A.Y - s.B.Y) > 0.0000001).ToList()
                If segments.Count = 0 Then Continue For
                Dim asLoop = ToLoop(segments)
                Dim wantPositive = l.IsOuter
                If (asLoop.SignedArea() > 0) <> wantPositive Then
                    segments.Reverse()
                    For Each s In segments
                        Dim a = s.A
                        s.A = s.B : s.B = a : s.Bulge = -s.Bulge
                    Next
                    asLoop = ToLoop(segments)
                End If
                If l.IsOuter AndAlso flat.Outer Is Nothing Then flat.Outer = asLoop Else flat.Holes.Add(asLoop)
                result.AddRange(segments)
            Next
            If flat.Outer IsNot Nothing Then pattern.Faces.Add(flat)
            Return result
        End Function

        Private Function ToLoop(segments As List(Of Segment)) As FlatLoop
            Dim result As New FlatLoop
            For Each s In segments
                result.Vertices.Add(New FlatVertex(s.A.X, s.A.Y, s.Bulge))
            Next
            Return result
        End Function

        Private Function FlangeSegments(use As BrepEdgeUse, place As Placement, normal As V3) As List(Of Segment)
            Dim result As New List(Of Segment)
            Dim edge = use.Edge
            If edge.Kind = CurveKind.Circle AndAlso Math.Abs(edge.Frame.Z.Dot(normal)) > 0.9999 Then
                ' Kaar jääb kaareks; üle poolringi kaar poolitatakse (bulge jääb mõistlikuks).
                Dim sweep = use.Sweep() * Math.Sign(edge.Frame.Z.Dot(normal))
                Dim pieces = If(Math.Abs(sweep) > Math.PI * 1.01, 2, 1)
                If edge.IsClosed Then pieces = 2
                For k = 0 To pieces - 1
                    Dim p1 = If(k = 0, use.StartPoint, use.PointAt(k / pieces)), p2 = If(k = pieces - 1, use.EndPoint, use.PointAt((k + 1) / pieces))
                    result.Add(New Segment With {.A = place.Map(p1), .B = place.Map(p2), .Bulge = Math.Tan(sweep / pieces / 4), .Edge = edge})
                Next
            Else
                Dim pts = use.Sample(0.02)
                For k = 0 To pts.Count - 2
                    result.Add(New Segment With {.A = place.Map(pts(k)), .B = place.Map(pts(k + 1)), .Edge = edge})
                Next
            End If
            Return result
        End Function

        Private Sub AddBendLines(target As List(Of FlatBendLine), strip As Strip, segments As List(Of Segment), fraction As Double, count As Integer, number As Integer)
            For Each part In MidLineParts(strip, segments, fraction, count = 1)
                Dim first = strip.At(part.Min, fraction), second = strip.At(part.Max, fraction)
                target.Add(New FlatBendLine With {.X1 = first.X, .Y1 = first.Y, .X2 = second.X, .Y2 = second.Y,
                    .Angle = strip.Bend.Angle / count, .Up = strip.Bend.Up, .Radius = strip.Bend.InnerRadius, .Allowance = strip.Allowance / count,
                    .BendIndex = strip.Bend.Index, .IsRolled = strip.Bend.IsRolled, .StepNumber = number,
                    .SourceStepNumber = If(count = 1, 0, If(strip.NearIndex = 0, number, count + 1 - number))})
            Next
        End Sub

        ' Painde joone lõigud: riba keskjoon (pool nurka) seal, kus see on silindritahkude sees (väljalõiked ja avad jäävad vahele).
        Private Function MidLineParts(strip As Strip, segments As List(Of Segment), fraction As Double, allowFallback As Boolean) As List(Of (Min As Double, Max As Double))
            Dim result As New List(Of (Min As Double, Max As Double))
            If strip.Allowance > 0.000001 Then
                Dim crossings As New List(Of Double)
                For Each seg In segments
                    Dim fa = ((seg.A.X - strip.Origin.X) * strip.Dx + (seg.A.Y - strip.Origin.Y) * strip.Dy) / strip.Allowance - fraction
                    Dim fb = ((seg.B.X - strip.Origin.X) * strip.Dx + (seg.B.Y - strip.Origin.Y) * strip.Dy) / strip.Allowance - fraction
                    If (fa < 0) = (fb < 0) Then Continue For
                    Dim k = fa / (fa - fb)
                    Dim x = seg.A.X + (seg.B.X - seg.A.X) * k, y = seg.A.Y + (seg.B.Y - seg.A.Y) * k
                    crossings.Add((x - strip.Origin.X) * strip.Ax + (y - strip.Origin.Y) * strip.Ay)
                Next
                crossings.Sort()
                If crossings.Count >= 2 AndAlso crossings.Count Mod 2 = 0 Then
                    For i = 0 To crossings.Count - 2 Step 2
                        If result.Count > 0 AndAlso crossings(i) - result(result.Count - 1).Max < 0.001 Then
                            result(result.Count - 1) = (result(result.Count - 1).Min, crossings(i + 1))
                        ElseIf crossings(i + 1) - crossings(i) > 0.001 Then
                            result.Add((crossings(i), crossings(i + 1)))
                        End If
                    Next
                    Return result
                End If
            End If
            If allowFallback Then result.AddRange(strip.Bend.Segments)
            Return result
        End Function

        Private Function StripSegments(use As BrepEdgeUse, strip As Strip) As List(Of Segment)
            Dim result As New List(Of Segment)
            Dim edge = use.Edge
            ' Teljega risti ringikaar ja teljesuunaline sirge on lahtilaotuses sirged; muu kõver punktidena.
            Dim straight = edge.Kind = CurveKind.Line OrElse (edge.Kind = CurveKind.Circle AndAlso Not edge.IsClosed AndAlso Math.Abs(edge.Frame.Z.Dot(strip.Bend.AxisDirection)) > 0.9999 AndAlso Math.Abs(use.Sweep()) < Math.PI * 1.9)
            Dim pts = If(straight, New List(Of V3) From {use.StartPoint, use.EndPoint}, use.Sample(0.02))
            For k = 0 To pts.Count - 2
                result.Add(New Segment With {.A = strip.Map(pts(k)), .B = strip.Map(pts(k + 1)), .Edge = edge})
            Next
            Return result
        End Function

        ' Eemaldab sirgel lõigul olevad vahetipud (ääre ja painderiba ühenduskohad).
        Private Function DropCollinear(source As FlatLoop) As FlatLoop
            Dim v = source.Vertices
            Dim changed = True
            While changed AndAlso v.Count > 3
                changed = False
                For i = v.Count - 1 To 0 Step -1
                    If v.Count <= 3 Then Exit For
                    Dim before = v((i - 1 + v.Count) Mod v.Count), here = v(i), after = v((i + 1) Mod v.Count)
                    If before.Bulge <> 0 OrElse here.Bulge <> 0 Then Continue For
                    Dim dx = after.X - before.X, dy = after.Y - before.Y
                    Dim len = Math.Sqrt(dx * dx + dy * dy)
                    If len < 0.000001 Then Continue For
                    Dim offset = Math.Abs((here.X - before.X) * dy - (here.Y - before.Y) * dx) / len
                    Dim along = ((here.X - before.X) * dx + (here.Y - before.Y) * dy) / len
                    If offset < 0.00001 AndAlso along > -0.00001 AndAlso along < len + 0.00001 Then
                        v.RemoveAt(i)
                        changed = True
                    End If
                Next
            End While
            Return source
        End Function

        ' Lõigud suletud kontuurideks (otspunktid kokku kuni 0,05 mm); Nothing, kui mõni ahel ei sulgu.
        Private Function Stitch(segments As List(Of Segment)) As List(Of FlatLoop)
            Dim loops As New List(Of FlatLoop)
            Dim used(segments.Count - 1) As Boolean
            Const tolerance As Double = 0.05
            For first = 0 To segments.Count - 1
                If used(first) Then Continue For
                Dim chain As New List(Of Segment) From {segments(first)}
                used(first) = True
                Dim startPoint = segments(first).A, current = segments(first).B
                Dim closed = False
                While True
                    Dim best = -1, bestD = tolerance
                    For k = 0 To segments.Count - 1
                        If used(k) Then Continue For
                        Dim d = Math.Max(Math.Abs(segments(k).A.X - current.X), Math.Abs(segments(k).A.Y - current.Y))
                        If d < bestD Then bestD = d : best = k
                    Next
                    Dim toStart = Math.Max(Math.Abs(startPoint.X - current.X), Math.Abs(startPoint.Y - current.Y))
                    ' Sulge, kui algus on vähemalt sama lähedal kui parim jätk (lühikesed lõigud ei tohi ahelat enneaegu sulgeda).
                    If best < 0 OrElse toStart <= bestD Then
                        closed = toStart < tolerance
                        Exit While
                    End If
                    used(best) = True
                    chain.Add(segments(best))
                    current = segments(best).B
                End While
                If Not closed Then Return Nothing
                loops.Add(DropCollinear(ToLoop(chain)))
            Next
            Return loops
        End Function
#End Region
    End Module
End Namespace
