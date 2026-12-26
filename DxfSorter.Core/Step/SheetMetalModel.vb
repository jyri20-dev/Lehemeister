Imports System.Globalization

Namespace StepImport

    Public Enum SheetMetalFailure
        ' Failis ei ole täpselt ühte tahket keha.
        NotSingleSolid
        ' Keha ei ole ühtlase paksusega leht.
        NotSheetMetal
        ' Painetes osalevad koonus- või splainpinnad (ei saa lahti laotada).
        NonDevelopable
        ' Äärte graaf on tsükliga, mille lahtilaotus ei sulgu.
        Cycle
        ' Leht on tuvastatud, aga ehitust ei osata käsitleda.
        Unsupported
    End Enum

    ' Lehtmetalli tuvastuse või lahtilaotuse tõrge eestikeelse selgitusega.
    Public Class SheetMetalException
        Inherits Exception
        Public ReadOnly Property Reason As SheetMetalFailure
        Public Sub New(reason As SheetMetalFailure, message As String)
            MyBase.New(message)
            Me.Reason = reason
        End Sub
    End Class

    ' Tasapinnaline äär (lehe ühe poole tahk).
    Public Class SheetFlange
        Public Property Index As Integer
        Public Property Face As BrepFace
        Public Property Normal As V3
        Public Property Area As Double
        Public ReadOnly Property Bends As New List(Of SheetBend)
    End Class

    ' Painde üks serv: puutujajoon, kus silinder läheb üle ääreks.
    Public Class BendSide
        ' Ühikvektor teljelt puutujajoonele.
        Public Property Radial As V3
        Public ReadOnly Property Flanges As New List(Of SheetFlange)
    End Class

    ' Paine: silindriline riba kahe ääre vahel.
    Public Class SheetBend
        Public Property Index As Integer
        Public ReadOnly Property Faces As New List(Of BrepFace)
        Public Property AxisPoint As V3
        Public Property AxisDirection As V3
        ' Silindri raadius baaspinnal ja painde siseraadius.
        Public Property SurfaceRadius As Double
        Public Property InnerRadius As Double
        ' Paindenurk kraadides, kõrvalekalle sirgest (90 = täisnurk).
        Public Property Angle As Double
        ' True: baaspind jääb painde sisse (äär tõuseb baaspinna normaali poole).
        Public Property Up As Boolean
        ' Suure raadiusega valtsitud osa (töökojas painutatakse mitme väikese sammuga).
        Public Property IsRolled As Boolean
        Public ReadOnly Property Sides As BendSide() = {New BendSide, New BendSide}
        ' Ulatus piki telge (AxisPoint + AxisDirection·s).
        Public Property AxisMin As Double
        Public Property AxisMax As Double
        ' Painde lõigud piki telge (mitu, kui samal joonel on väljalõikega eraldatud osad).
        Public ReadOnly Property Segments As New List(Of (Min As Double, Max As Double))
        ' +1/−1: pöörde suund ümber telje küljelt 0 küljele 1.
        Public Property Turn As Double = 1

        Public ReadOnly Property Length As Double
            Get
                Return AxisMax - AxisMin
            End Get
        End Property
        Public ReadOnly Property FlangeA As SheetFlange
            Get
                Return Sides(0).Flanges.FirstOrDefault()
            End Get
        End Property
        Public ReadOnly Property FlangeB As SheetFlange
            Get
                Return Sides(1).Flanges.FirstOrDefault()
            End Get
        End Property

        ' Punkti nurk (rad) küljest 0 külje 1 suunas, vahemikus [0, paindenurk].
        Public Function AngleOf(p As V3) As Double
            Dim d = p - AxisPoint
            Dim radial = d - AxisDirection * d.Dot(AxisDirection)
            Dim r0 = Sides(0).Radial
            Dim a = Math.Atan2(r0.Cross(radial).Dot(AxisDirection) * Turn, r0.Dot(radial))
            Dim total = Angle * Math.PI / 180
            If a < -(2 * Math.PI - total) / 2 Then a += 2 * Math.PI
            Return a
        End Function

        Public Function AxialOf(p As V3) As Double
            Return (p - AxisPoint).Dot(AxisDirection)
        End Function
    End Class

    ' Lehtmetalldetail STEP-kehast: paksus, ääred (lehe üks pool = baaspind) ja painded koos äärte graafiga.
    Public Class SheetMetalModel
        ' Siseraadius üle selle kordse paksusest loetakse valtsitud osaks.
        Public Const RolledRadiusFactor As Double = 4

        Public Property Name As String = ""
        Public Property Thickness As Double
        Public ReadOnly Property Flanges As New List(Of SheetFlange)
        Public ReadOnly Property Bends As New List(Of SheetBend)
        Public ReadOnly Property Warnings As New List(Of String)
        Public Property Solid As BrepSolid
        ''' <summary>Mudel on tehtud kandiku joonisest ja ristuvate painete nurgad on lihtsustatud (<see cref="Bending.BentSolidStep.Write"/>):
        ''' töökoja lahtilaotus taastab nende järgi joonise nurgasälgud. Nothing tavalise STEP-i puhul.</summary>
        Public Property Corners As Bending.BentSolidReport
        ' Baaspinna (lehe ühe poole) tahud.
        Public ReadOnly Property SkinFaces As New HashSet(Of BrepFace)
        ' 1.13.36: mudeli lõikeservad on ümardatud (servamurre, nt R0,5 "all edges broken"). Lehe pinna tahud lõpevad siis ümarduse
        ' alguses, selle raadiuse võrra päris servast seespool; lahtilaotus nihutab kontuuri sama palju tagasi välja. 0 = teravad servad.
        Public Property EdgeBreak As Double

        Public ReadOnly Property HasRolledBends As Boolean
            Get
                Return Bends.Any(Function(b) b.IsRolled)
            End Get
        End Property

        Private Shared Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.InvariantCulture)
        End Function

        ''' <summary>corners: joonisest tehtud mudeli kirjeldus (BentSolidStep.Write). Põhipind on siis joonise pealmine pool, nii et lahtilaotus on
        ''' sama pidi kui joonis (1.43.0: enne otsustas selle pindade suurus ja lahtilaotus võis tulla peegelpildis, nooled vastupidi).</summary>
        Public Shared Function Load(fileName As String, Optional corners As Bending.BentSolidReport = Nothing) As SheetMetalModel
            Dim model = FromStep(StepFile.Load(fileName), corners)
            If model.Name.Length = 0 OrElse model.Name = "NONE" Then model.Name = IO.Path.GetFileNameWithoutExtension(fileName)
            Return model
        End Function

        Public Shared Function FromStep(source As StepFile, Optional corners As Bending.BentSolidReport = Nothing) As SheetMetalModel
            Dim reader As New BrepReader(source)
            Dim solids As List(Of BrepSolid)
            Try
                solids = reader.ReadSolids()
            Catch ex As StepFormatException
                Throw New SheetMetalException(SheetMetalFailure.NotSingleSolid, "STEP-faili geomeetriat ei õnnestunud lugeda: " & ex.Message)
            End Try
            If solids.Count = 0 Then Throw New SheetMetalException(SheetMetalFailure.NotSingleSolid, "STEP-failis ei ole tahket keha (MANIFOLD_SOLID_BREP). Pinnamudelit ei saa lahti laotada.")
            If solids.Count > 1 Then Throw New SheetMetalException(SheetMetalFailure.NotSingleSolid, "STEP-failis on " & solids.Count.ToString(CultureInfo.InvariantCulture) & " keha (koost). Salvesta iga lehtdetail eraldi STEP-failiks.")
            Dim model = FromSolid(solids(0), corners)
            model.Warnings.AddRange(reader.Warnings.Take(5))
            Return model
        End Function

        ' Serv on sile, kui mõlema tahu välisnormaalid langevad serva peal kokku (leht jätkub; lõikeserv on ~90° all).
        Private Shared Function IsSmooth(edge As BrepEdge) As Boolean
            If edge.Faces.Count <> 2 Then Return False
            Dim use As New BrepEdgeUse With {.Edge = edge}
            For Each fraction In {0.31, 0.69}
                Dim p = use.PointAt(fraction)
                Dim n1 As V3, n2 As V3
                If Not edge.Faces(0).TryNormalAt(p, n1) OrElse Not edge.Faces(1).TryNormalAt(p, n2) Then Return False
                If n1.Dot(n2) < 0.999 Then Return False
            Next
            Return True
        End Function

        Private Shared Function Flood(seed As BrepFace, smooth As Dictionary(Of BrepEdge, Boolean), Optional barrier As HashSet(Of BrepFace) = Nothing) As HashSet(Of BrepFace)
            Dim result As New HashSet(Of BrepFace) From {seed}
            Dim queue As New Queue(Of BrepFace)
            queue.Enqueue(seed)
            While queue.Count > 0
                Dim face = queue.Dequeue()
                For Each use In face.AllUses()
                    Dim isSmoothEdge As Boolean
                    If Not smooth.TryGetValue(use.Edge, isSmoothEdge) Then
                        isSmoothEdge = IsSmooth(use.Edge)
                        smooth(use.Edge) = isSmoothEdge
                    End If
                    If Not isSmoothEdge Then Continue For
                    For Each other In use.Edge.Faces
                        If barrier IsNot Nothing AndAlso barrier.Contains(other) Then Continue For
                        If result.Add(other) Then queue.Enqueue(other)
                    Next
                Next
            End While
            Return result
        End Function

        ' Tahu tippude ümbris seemne tasapinna teljestikus (kattuvuse kontrolliks).
        Private Shared Sub PlaneBox(face As BrepFace, frame As Frame3, ByRef minX As Double, ByRef maxX As Double, ByRef minY As Double, ByRef maxY As Double)
            minX = Double.MaxValue : minY = Double.MaxValue : maxX = Double.MinValue : maxY = Double.MinValue
            For Each use In face.AllUses()
                For Each p In {use.StartPoint, use.PointAt(0.5)}
                    Dim x = (p - frame.Origin).Dot(frame.X), y = (p - frame.Origin).Dot(frame.Y)
                    minX = Math.Min(minX, x) : maxX = Math.Max(maxX, x) : minY = Math.Min(minY, y) : maxY = Math.Max(maxY, y)
                Next
            Next
        End Sub

        ' Seemnega vastassuunaline lähim tasapind selle taga (lehe teine pool); Nothing, kui ei ole.
        Private Shared Function Opposite(seed As BrepFace, candidates As IEnumerable(Of BrepFace), ByRef distance As Double) As BrepFace
            Dim best As BrepFace = Nothing
            distance = Double.MaxValue
            Dim n = seed.PlaneNormal
            Dim ax0, ax1, ay0, ay1 As Double
            PlaneBox(seed, seed.Frame, ax0, ax1, ay0, ay1)
            For Each other In candidates
                If other Is seed OrElse other.Kind <> SurfaceKind.Plane OrElse other.PlaneNormal.Dot(n) > -0.9995 Then Continue For
                Dim d = (seed.Frame.Origin - other.Frame.Origin).Dot(n)
                If d < 0.05 OrElse d >= distance Then Continue For
                Dim bx0, bx1, by0, by1 As Double
                PlaneBox(other, seed.Frame, bx0, bx1, by0, by1)
                If bx0 > ax1 - 0.001 OrElse bx1 < ax0 + 0.001 OrElse by0 > ay1 - 0.001 OrElse by1 < ay0 + 0.001 Then Continue For
                best = other
                distance = d
            Next
            Return best
        End Function

        ' Kas seemne taga on vastassuunaline tasapind täpselt paksuse kaugusel (kattuva ümbrisega)?
        Private Shared Function HasBackAt(seed As BrepFace, candidates As IEnumerable(Of BrepFace), thickness As Double) As Boolean
            Dim n = seed.PlaneNormal
            Dim ax0, ax1, ay0, ay1 As Double
            PlaneBox(seed, seed.Frame, ax0, ax1, ay0, ay1)
            For Each other In candidates
                If other Is seed OrElse other.Kind <> SurfaceKind.Plane OrElse other.PlaneNormal.Dot(n) > -0.9995 Then Continue For
                Dim d = (seed.Frame.Origin - other.Frame.Origin).Dot(n)
                If Math.Abs(d - thickness) > 0.02 Then Continue For
                Dim bx0, bx1, by0, by1 As Double
                PlaneBox(other, seed.Frame, bx0, bx1, by0, by1)
                If bx0 > ax1 - 0.001 OrElse bx1 < ax0 + 0.001 OrElse by0 > ay1 - 0.001 OrElse by1 < ay0 + 0.001 Then Continue For
                Return True
            Next
            Return False
        End Function

        ' Kas tasapind on joonise pealmine pool (samal tasandil ja sama suunaga kui BentSolidReport.TopPoint/TopNormal).
        Private Shared Function IsDrawingTop(face As BrepFace, corners As Bending.BentSolidReport) As Boolean
            If face.Kind <> SurfaceKind.Plane OrElse corners.TopNormal.Length < 0.5 OrElse face.PlaneNormal.Dot(corners.TopNormal) < 0.9999 Then Return False
            Return Math.Abs((face.Frame.Origin - corners.TopPoint).Dot(corners.TopNormal)) < 0.01
        End Function

        Private Shared Function SameCylinder(a As BrepFace, b As BrepFace) As Boolean
            If Math.Abs(a.Radius - b.Radius) > 0.01 OrElse a.SameSense <> b.SameSense OrElse Math.Abs(a.Frame.Z.Dot(b.Frame.Z)) < 0.999999 Then Return False
            Dim d = b.Frame.Origin - a.Frame.Origin
            Return (d - a.Frame.Z * d.Dot(a.Frame.Z)).Length < 0.01
        End Function

        Public Shared Function FromSolid(solid As BrepSolid, Optional corners As Bending.BentSolidReport = Nothing) As SheetMetalModel
            Dim model As New SheetMetalModel With {.Solid = solid, .Name = solid.Name, .Corners = corners}
            Dim smooth As New Dictionary(Of BrepEdge, Boolean)
            Dim planes = solid.Faces.Where(Function(f) f.Kind = SurfaceKind.Plane).Select(Function(f) (Face:=f, Area:=f.ApproxArea())).OrderByDescending(Function(x) x.Area).ToList()
            If planes.Count < 2 Then Throw New SheetMetalException(SheetMetalFailure.NotSheetMetal, "Kehal ei ole tasapinnalisi ääri; lehtmetalldetaili ei tuvastatud.")
            ' 1. Baaspind: suurimast tasapinnast siledate servade kaudu; vastaspool on lähim vastassuunaline tasapind selle taga.
            Dim skinA As HashSet(Of BrepFace) = Nothing, skinB As HashSet(Of BrepFace) = Nothing
            For Each candidate In planes.Take(8)
                Dim a = Flood(candidate.Face, smooth)
                Dim t As Double
                Dim partner = Opposite(candidate.Face, solid.Faces.Where(Function(f) Not a.Contains(f)), t)
                If partner Is Nothing Then Continue For
                Dim b = Flood(partner, smooth)
                If b.Overlaps(a) Then Continue For
                ' Lehe pinnad peavad olema servadest suuremad: seeme vähemalt paksuse laiune.
                If candidate.Area < t * t Then Continue For
                ' Terava sisenurgaga (r = 0) detailil on painde silindrid ainult välispoolel: baaspinnaks rohkemate tahkudega pool.
                If b.Count > a.Count OrElse (b.Count = a.Count AndAlso corners IsNot Nothing AndAlso b.Any(Function(f) IsDrawingTop(f, corners))) Then
                    skinA = b : skinB = a
                Else
                    skinA = a : skinB = b
                End If
                model.Thickness = t
                Exit For
            Next
            ' 1.13.36 (kasutaja 21.12.2026): ümardatud lõikeservadega mudel (servamurre R0,5). Ümardus teeb kõik servad siledaks, nii et
            ' sileda serva kaudu jõutakse lehe ühelt poolelt teisele ja vastaspinda ei leita. Teine katse: paksus võetakse lähimast
            ' vastassuunalisest tasapinnast ja väikesed kumerad silindrid (r ≤ paksus/4 – painde välispind on alati suurem) on tõkked.
            If skinA Is Nothing Then
                For Each candidate In planes.Take(8)
                    Dim t As Double
                    If Opposite(candidate.Face, solid.Faces, t) Is Nothing OrElse candidate.Area < t * t Then Continue For
                    Dim limit = t / 4
                    Dim barrier As New HashSet(Of BrepFace)(solid.Faces.Where(Function(f) f.Kind = SurfaceKind.Cylinder AndAlso Not f.IsConcave AndAlso f.Radius <= limit + 0.0001))
                    If barrier.Count = 0 Then Continue For
                    Dim a = Flood(candidate.Face, smooth, barrier)
                    Dim partner = Opposite(candidate.Face, solid.Faces.Where(Function(f) Not a.Contains(f) AndAlso Not barrier.Contains(f)), t)
                    If partner Is Nothing Then Continue For
                    Dim b = Flood(partner, smooth, barrier)
                    If b.Overlaps(a) Then Continue For
                    If b.Count > a.Count Then
                        skinA = b : skinB = a
                    Else
                        skinA = a : skinB = b
                    End If
                    model.Thickness = t
                    ' Servamurde raadius: lehe pinnaga külgnevate tõkkesilindrite suurim raadius.
                    Dim skin = skinA
                    Dim touching = barrier.Where(Function(f) f.AllUses().Any(Function(u) u.Edge.Faces.Any(Function(x) skin.Contains(x)))).ToList()
                    model.EdgeBreak = If(touching.Count = 0, 0.0, touching.Max(Function(f) f.Radius))
                    If model.EdgeBreak > 0 Then model.Warnings.Add("Mudeli lõikeservad on ümardatud R" & Fmt(model.EdgeBreak) & " (servamurre): lahtilaotus on arvestatud terava servani. Kontrolli üldmõõte.")
                    Exit For
                Next
            End If
            If skinA Is Nothing Then Throw New SheetMetalException(SheetMetalFailure.NotSheetMetal, "Keha ei ole ühtlase paksusega leht: suurimal tasapinnal puudub paralleelne vastaspind.")
            Dim thickness = model.Thickness
            For Each f In skinA
                model.SkinFaces.Add(f)
            Next
            ' 2. Iga baaspinna tasapinna taga peab olema vastaspind kaugusel t.
            Dim mismatched = 0, flangeFaces = skinA.Where(Function(f) f.Kind = SurfaceKind.Plane).OrderBy(Function(f) f.Id).ToList()
            For Each f In flangeFaces
                ' 1.22.1 (kasutaja 23.12.2026, Joonestusest tulnud kahe ristuva paindega detail): lähim vastassuunaline tasapind ei pruugi olla
                ' lehe teine pool – kõrvalääre otsaserv võib jääda ääre sisepinna taha lähemale kui paksus (väikese siseraadiusega nurk).
                ' Seepärast loeb, kas paksuse kaugusel on vastaspind olemas, mitte ainult kõige lähem tasapind.
                If Not HasBackAt(f, solid.Faces.Where(Function(x) Not skinA.Contains(x)), thickness) Then mismatched += 1
            Next
            If mismatched * 2 > flangeFaces.Count Then Throw New SheetMetalException(SheetMetalFailure.NotSheetMetal, "Keha ei ole ühtlase paksusega leht (paksus " & Fmt(thickness) & " mm kehtib ainult osal pindadest).")
            If mismatched > 0 Then model.Warnings.Add(mismatched.ToString(CultureInfo.InvariantCulture) & " äärel ei leitud vastaspinda kaugusel " & Fmt(thickness) & " mm (vormitud või õhendatud koht?).")
            ' 3. Mitte-lahtilaotatavad pinnad lehe pinnas.
            Dim odd = skinA.Where(Function(f) f.Kind = SurfaceKind.Cone OrElse f.Kind = SurfaceKind.Other).ToList()
            If odd.Count > 0 Then
                Dim cones = odd.Where(Function(f) f.Kind = SurfaceKind.Cone).Count()
                Throw New SheetMetalException(SheetMetalFailure.NonDevelopable, "Detaili painetes on " & If(cones > 0, cones.ToString(CultureInfo.InvariantCulture) & " koonuspinda", "") & If(cones > 0 AndAlso odd.Count > cones, " ja ", "") &
                    If(odd.Count > cones, (odd.Count - cones).ToString(CultureInfo.InvariantCulture) & " vabakujulist (splain)pinda", "") & "; sellist painet ei saa siin lahti laotada (paksus " & Fmt(thickness) & " mm).")
            End If
            ' 4. Ääred.
            Dim flangeOf As New Dictionary(Of BrepFace, SheetFlange)
            For Each f In flangeFaces
                Dim flange As New SheetFlange With {.Index = model.Flanges.Count, .Face = f, .Normal = f.PlaneNormal, .Area = f.ApproxArea()}
                model.Flanges.Add(flange)
                flangeOf(f) = flange
            Next
            ' 5. Painded: sama teljega ja raadiusega kõrvuti silindritahud on üks paine.
            Dim cylinders = skinA.Where(Function(f) f.Kind = SurfaceKind.Cylinder).OrderBy(Function(f) f.Id).ToList()
            Dim group As New Dictionary(Of BrepFace, List(Of BrepFace))
            For Each c In cylinders
                group(c) = New List(Of BrepFace) From {c}
            Next
            For Each c In cylinders
                For Each use In c.AllUses()
                    Dim other = use.Edge.Faces.FirstOrDefault(Function(x) x IsNot c)
                    If other Is Nothing OrElse Not group.ContainsKey(other) OrElse group(other) Is group(c) OrElse Not SameCylinder(c, other) Then Continue For
                    Dim merged = group(c), absorbed = group(other)
                    merged.AddRange(absorbed)
                    For Each x In absorbed
                        group(x) = merged
                    Next
                Next
            Next
            Dim pending As New List(Of SheetBend)
            For Each faces In group.Values.Distinct().OrderBy(Function(g) g.Min(Function(x) x.Id))
                Dim bend = BuildBend(faces, skinA, flangeOf, thickness, model.Warnings)
                If bend IsNot Nothing Then pending.Add(bend)
            Next
            ' Samal joonel olevad painded (vahel väljalõige või eraldi lapatsid) on üks paine mitme lõiguga, nagu BySoftis.
            For Each bend In pending
                Dim same As SheetBend = Nothing, swapped = False
                For Each x In model.Bends
                    If Not SameCylinder(x.Faces(0), bend.Faces(0)) Then Continue For
                    If x.Sides(0).Radial.Dot(bend.Sides(0).Radial) > 0.99999 AndAlso x.Sides(1).Radial.Dot(bend.Sides(1).Radial) > 0.99999 Then same = x : swapped = False : Exit For
                    If x.Sides(0).Radial.Dot(bend.Sides(1).Radial) > 0.99999 AndAlso x.Sides(1).Radial.Dot(bend.Sides(0).Radial) > 0.99999 Then same = x : swapped = True : Exit For
                Next
                If same IsNot Nothing Then
                    Dim shift = (bend.AxisPoint - same.AxisPoint).Dot(same.AxisDirection), sign = If(bend.AxisDirection.Dot(same.AxisDirection) > 0, 1.0, -1.0)
                    Dim lo = shift + Math.Min(sign * bend.AxisMin, sign * bend.AxisMax), hi = shift + Math.Max(sign * bend.AxisMin, sign * bend.AxisMax)
                    same.Segments.Add((lo, hi))
                    same.AxisMin = Math.Min(same.AxisMin, lo)
                    same.AxisMax = Math.Max(same.AxisMax, hi)
                    same.Faces.AddRange(bend.Faces)
                    For i = 0 To 1
                        For Each flange In bend.Sides(If(swapped, 1 - i, i)).Flanges
                            If Not same.Sides(i).Flanges.Contains(flange) Then same.Sides(i).Flanges.Add(flange) : flange.Bends.Add(same)
                        Next
                    Next
                    Continue For
                End If
                bend.Segments.Add((bend.AxisMin, bend.AxisMax))
                bend.Index = model.Bends.Count
                model.Bends.Add(bend)
                For Each side In bend.Sides
                    For Each flange In side.Flanges
                        flange.Bends.Add(bend)
                    Next
                Next
            Next
            For Each bend In model.Bends.Where(Function(b) b.IsRolled)
                model.Warnings.Add("Paine " & (bend.Index + 1).ToString(CultureInfo.InvariantCulture) & ": suur raadius R" & Fmt(bend.InnerRadius) & " (" & Fmt(bend.Angle) & "°) on valtsitud osa; töökojas painutatakse see mitme väikese sammuga.")
            Next
            Return model
        End Function

        Private Shared Function BuildBend(faces As List(Of BrepFace), skin As HashSet(Of BrepFace), flangeOf As Dictionary(Of BrepFace, SheetFlange), thickness As Double, warnings As List(Of String)) As SheetBend
            Dim first = faces(0)
            Dim axis = first.Frame.Z, origin = first.Frame.Origin
            Dim bend As New SheetBend With {.AxisPoint = origin, .AxisDirection = axis, .SurfaceRadius = first.Radius, .Up = first.IsConcave}
            bend.Faces.AddRange(faces)
            bend.InnerRadius = If(first.IsConcave, first.Radius, first.Radius - thickness)
            If bend.InnerRadius < -0.01 Then Throw New SheetMetalException(SheetMetalFailure.NotSheetMetal, "Painde välisraadius R" & Fmt(first.Radius) & " on väiksem kui lehe paksus " & Fmt(thickness) & " mm; keha ei ole korrektne lehtdetail.")
            bend.InnerRadius = Math.Max(0, bend.InnerRadius)
            Dim inGroup As New HashSet(Of BrepFace)(faces)
            ' Puutujajooned: teljega paralleelsed sirged servad, mille teine tahk ei kuulu samasse silindrisse.
            Dim lines As New List(Of (Radial As V3, Other As BrepFace))
            Dim meanRadial As New V3(0, 0, 0)
            bend.AxisMin = Double.MaxValue : bend.AxisMax = Double.MinValue
            For Each face In faces
                For Each use In face.AllUses()
                    For Each p In use.Sample(0.2)
                        Dim d = p - origin
                        Dim s = d.Dot(axis)
                        bend.AxisMin = Math.Min(bend.AxisMin, s) : bend.AxisMax = Math.Max(bend.AxisMax, s)
                        meanRadial += (d - axis * s).Unit()
                    Next
                    If use.Edge.Kind <> CurveKind.Line Then Continue For
                    Dim direction = (use.EndPoint - use.StartPoint).Unit()
                    If Math.Abs(direction.Dot(axis)) < 0.9999 Then Continue For
                    Dim other = use.Edge.Faces.FirstOrDefault(Function(x) x IsNot face)
                    If other Is Nothing OrElse inGroup.Contains(other) Then Continue For
                    Dim m = use.PointAt(0.5) - origin
                    lines.Add(((m - axis * m.Dot(axis)).Unit(), other))
                Next
            Next
            ' Rühmita nurga järgi.
            Dim clusters As New List(Of (Radial As V3, Others As List(Of BrepFace)))
            For Each line In lines
                Dim index = clusters.FindIndex(Function(c) c.Radial.Dot(line.Radial) > 0.99999)
                If index < 0 Then
                    clusters.Add((line.Radial, New List(Of BrepFace) From {line.Other}))
                Else
                    clusters(index).Others.Add(line.Other)
                End If
            Next
            Dim hasFlange = Function(c As (Radial As V3, Others As List(Of BrepFace))) c.Others.Any(Function(o) flangeOf.ContainsKey(o))
            Dim chained = clusters.Where(Function(c) c.Others.Any(Function(o) skin.Contains(o) AndAlso Not flangeOf.ContainsKey(o))).Count()
            If chained > 0 Then Throw New SheetMetalException(SheetMetalFailure.Unsupported, "Kaks erineva raadiuse või teljega painet on kõrvuti ilma sirge ääreta (R" & Fmt(first.Radius) & "); sellist kuju ei osata lahti laotada.")
            Dim withFlange = clusters.Where(hasFlange).ToList()
            If withFlange.Count = 0 OrElse clusters.Count < 2 Then
                warnings.Add("Silinderpind R" & Fmt(first.Radius) & " ei ühenda ääri (suletud toru või üksik kaar); jäeti vahele.")
                Return Nothing
            End If
            If withFlange.Count > 2 Then Throw New SheetMetalException(SheetMetalFailure.Unsupported, "Painde R" & Fmt(first.Radius) & " küljes on ääred rohkem kui kahel nurgal; sellist kuju ei osata lahti laotada.")
            Dim side0 = withFlange(0)
            Dim side1 = If(withFlange.Count = 2, withFlange(1), clusters.Where(Function(c) c.Radial.Dot(side0.Radial) < 0.99999).OrderBy(Function(c) c.Radial.Dot(side0.Radial)).First())
            For i = 0 To 1
                Dim source = If(i = 0, side0, side1)
                bend.Sides(i).Radial = source.Radial
                For Each other In source.Others.Distinct()
                    Dim flange As SheetFlange = Nothing
                    If flangeOf.TryGetValue(other, flange) AndAlso Not bend.Sides(i).Flanges.Contains(flange) Then bend.Sides(i).Flanges.Add(flange)
                Next
                bend.Sides(i).Flanges.Sort(Function(a, b) b.Area.CompareTo(a.Area))
            Next
            ' Nurk: külgede radiaalide vahe; keskmine radiaal näitab, kummal pool kaar on (üle 180° kaared).
            Dim r0 = bend.Sides(0).Radial, r1 = bend.Sides(1).Radial
            Dim small = Math.Acos(Math.Max(-1, Math.Min(1, r0.Dot(r1))))
            Dim mean = meanRadial - axis * meanRadial.Dot(axis)
            Dim turnSign = If(r0.Cross(mean).Dot(axis) >= 0, 1.0, -1.0)
            If mean.Length < 0.000001 Then turnSign = If(r0.Cross(r1).Dot(axis) >= 0, 1.0, -1.0)
            Dim smallSign = If(r0.Cross(r1).Dot(axis) >= 0, 1.0, -1.0)
            Dim total = If(small > 0.01 AndAlso small < Math.PI - 0.01 AndAlso smallSign <> turnSign, 2 * Math.PI - small, small)
            bend.Turn = turnSign
            bend.Angle = total * 180 / Math.PI
            bend.IsRolled = bend.InnerRadius > RolledRadiusFactor * thickness
            Return bend
        End Function
    End Class
End Namespace
