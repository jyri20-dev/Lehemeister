Imports System.IO
Imports DxfSorter.Drafting
Imports DxfSorter.StepImport

Namespace Bending

    ' 1.40.0: lehtdetail olemasolevast STEP-failist või 2D lahtilaotusest ning tagasi DXF-iks. Lugemine ja laotamine on samad, mida
    ' kasutab Painutus; siin ainult pannakse tulemus SheetPart-i kujule.
    Partial Public NotInheritable Class SheetPart

        Private Shared Function CurvesOf(vertices As IList(Of FlatVertex)) As List(Of DraftCurve)
            Dim result As New List(Of DraftCurve)
            For i = 0 To vertices.Count - 1
                Dim a = vertices(i), b = vertices((i + 1) Mod vertices.Count)
                Dim p As New DPoint(a.X, a.Y), q As New DPoint(b.X, b.Y)
                If p.DistanceTo(q) < 0.000001 Then Continue For
                If Math.Abs(a.Bulge) < 0.000000001 Then
                    result.Add(DraftCurve.Line(p, q))
                    Continue For
                End If
                Dim sweep = 4 * Math.Atan(a.Bulge)
                Dim chord = q - p
                Dim center = 0.5 * (p + q) + (chord.Size / 2 / Math.Tan(sweep / 2)) * chord.Unit().Left()
                result.Add(DraftCurve.Arc(center, center.DistanceTo(p), (p - center).Angle, sweep))
            Next
            ' Kahest poolkaarest ring on ring.
            If result.Count = 2 AndAlso result.All(Function(curve) curve.IsArc) AndAlso result(0).Center.DistanceTo(result(1).Center) < 0.0005 AndAlso
                Math.Abs(result(0).Radius - result(1).Radius) < 0.0005 Then Return New List(Of DraftCurve) From {DraftCurve.Circle(result(0).Center, result(0).Radius)}
            Return result
        End Function

        ''' <summary>Kaar või sirge joonise lõigust.</summary>
        Public Shared Function CurveOf(segment As DrawSegment) As DraftCurve
            If Not segment.IsArc Then Return DraftCurve.Line(New DPoint(segment.X1, segment.Y1), New DPoint(segment.X2, segment.Y2))
            Dim sweep = segment.A1 - segment.A0
            While sweep <= 0.000000001
                sweep += DraftCurve.TwoPi
            End While
            Return DraftCurve.Arc(New DPoint(segment.CX, segment.CY), segment.R, segment.A0, sweep)
        End Function

        ''' <summary>
        ''' Lehtdetail STEP-failist: seinad ja painded tuntakse ära ja detail laotatakse lahti. Kui fail ei ole ühe paksusega lehtdetail,
        ''' tuleb SheetMetalException (siis jääb see üldiseks kehaks).
        ''' </summary>
        Public Shared Function FromStep(fileName As String) As SheetPart
            Dim own = Recall(fileName)
            If own IsNot Nothing Then Return own
            Dim result = FlatOfStep(fileName)
            ' Kontroll: sama kirjeldus peab kokku voltides õnnestuma, muidu ei saaks seda ka näidata.
            ' Üle painde ulatuv ava kaoks samast kirjeldusest tehtud kehast: siis jääb mudel tavaliseks kehaks.
            If result.Fold("").Skipped > 0 Then Throw New SheetMetalException(SheetMetalFailure.NotSheetMetal, "Üks ava ulatub painde alasse.")
            Return result
        End Function

        ''' <summary>1.44.1: STEP-keha lahtilaotus (kontuur, avad, paindejooned) ka siis, kui samast kirjeldusest kokku voltides läheks midagi
        ''' kaduma. Sobib 2D jooniseks; keha ise jääb alles nii, nagu see failis on.</summary>
        Public Shared Function FlatOfStep(fileName As String) As SheetPart
            Dim model = SheetMetalModel.FromStep(StepFile.Load(fileName))
            Dim pattern = Unfolder.Unfold(model, Unfolder.KFactorAllowance(model.Thickness, BentSolidStep.KFactor))
            If pattern.Contours.Count <> 1 Then Throw New SheetMetalException(SheetMetalFailure.NotSheetMetal, "Lahtilaotus ei tulnud ühe kontuurina.")
            Dim result = Plate(CurvesOf(pattern.Contours(0).Vertices), pattern.Holes.Select(Function(hole) CurvesOf(hole.Vertices)), model.Thickness)
            If result Is Nothing Then Throw New SheetMetalException(SheetMetalFailure.NotSheetMetal, "Lahtilaotuse kontuur ei ole kinni.")
            result.Marks.AddRange(pattern.BendLines.Select(Function(line) New DrawingBendMark With {.X1 = line.X1, .Y1 = line.Y1, .X2 = line.X2, .Y2 = line.Y2, .Angle = line.Angle, .Up = line.Up, .Radius = line.Radius, .Length = line.Length}))
            result.RootInFlat()
            Return result
        End Function

        ''' <summary>Lehtdetail 2D lahtilaotusest: kontuur, avad ja paindejooned (kihid Bend Lines Up / Down, BEND …). Paksus 0: loetakse jooniselt.
        ''' toolFactor: valitud tööriista K-tegur joonisele, kus oma tegurit (K=…) ei ole; 0 = vaikimisi tegur. deduction: tööriista
        ''' mahaarvamine 90° juures. Kui paindejoonel on oma raadius, tuleb tegur sellest: sama raadius annab siis samad välismõõdud ka
        ''' siis, kui see anti 3D-s.</summary>
        Public Shared Function FromDrawing(fileName As String, thickness As Double, radius As Double, Optional toolFactor As Double = 0, Optional deduction As Func(Of Double, Double) = Nothing) As SheetPart
            Dim sheet = DrawingSheetBends.Read(fileName)
            ' Paindejoonteta joonis on tasane plaat.
            Dim blank = If(sheet?.Blank, FlatBlank.Load(fileName))
            Dim result = Plate(blank.Contour.Select(AddressOf CurveOf).ToList(),
                               blank.Holes.Select(Function(hole) New List(Of DraftCurve) From {DraftCurve.Circle(New DPoint(hole.X, hole.Y), hole.Diameter / 2)}).
                               Concat(blank.Cutouts.Select(Function(cut) cut.Select(AddressOf CurveOf).ToList())), thickness)
            If result Is Nothing Then Throw New InvalidDataException("Joonise kontuur ei ole kinni.")
            Dim drawn = If(sheet?.Marks, New List(Of DrawingBendMark))
            Dim tool = NeutralFor(drawn.Where(Function(mark) Not ClosedHem.IsHem(mark.Angle)).Select(Function(mark) If(Double.IsNaN(mark.Radius), radius, mark.Radius)), thickness, radius, toolFactor, deduction)
            Dim neutral = drawn.Select(Function(mark) mark.KFactor).Where(Function(value) Not Double.IsNaN(value)).DefaultIfEmpty(If(tool > 0, tool, BentSolidStep.KFactor)).First()
            result.KFactor = neutral
            For Each mark In If(sheet?.Marks, New List(Of DrawingBendMark))
                result.Marks.Add(New DrawingBendMark With {.X1 = mark.X1, .Y1 = mark.Y1, .X2 = mark.X2, .Y2 = mark.Y2, .Up = mark.Up, .Length = mark.Length,
                    .Angle = If(Double.IsNaN(mark.Angle) OrElse mark.Angle <= 0, 90, mark.Angle), .Radius = If(Double.IsNaN(mark.Radius), radius, mark.Radius)})
            Next
            For Each mark In result.Marks.Where(Function(one) ClosedHem.IsHem(one.Angle))
                mark.Zone = ZoneFor(mark.Angle, mark.Radius, result.Thickness, result.KFactor)
            Next
            result.RootInFlat()
            result.Fold("")
            Return result
        End Function

        ''' <summary>
        ''' Lehtdetail mõõtudega profiilist (Painutuse L, U, Z … ): kõige pikem külg on põhiplaat, teised on selle servades. Mõõdud, nurgad ja
        ''' raadiused jäävad samaks; painde ala laius on K-teguriga nagu igal Joonestuse detailil, mitte valitud tööriista tabelist.
        ''' </summary>
        Public Shared Function FromProfile(profile As FlatResult, width As Double) As SheetPart
            If profile Is Nothing OrElse profile.OuterSegments Is Nothing OrElse profile.BendCount < 1 Then Throw New InvalidDataException("Profiilil ei ole ühtegi painet.")
            If Not (width > 0) OrElse Not Double.IsFinite(width) Then Throw New InvalidDataException("Painde pikkus puudub.")
            Dim thickness = profile.Thickness, count = profile.BendCount
            Dim radius = Enumerable.Range(0, count).Select(Function(index) Math.Max(profile.RadiusAt(index), 0.05)).ToArray()
            Dim result As New SheetPart With {.Thickness = thickness}
            ' Tasased osad on samad; välismõõt loetakse siin üle 90° painde juures painde puutujani, Painutuses pikendatud pindade lõikeni.
            Dim taken = Enumerable.Range(0, count).Select(Function(index) If(ClosedHem.IsHem(profile.Angles(index)), ClosedHem.OuterSetback(radius(index), thickness), profile.SetbackAt(index))).ToArray()
            Dim own = Enumerable.Range(0, count).Select(Function(index) result.Setback(New Flange With {.Angle = profile.Angles(index), .Radius = radius(index)})).ToArray()
            Dim outer = Enumerable.Range(0, count + 1).Select(Function(index) profile.OuterSegments(index) + If(index > 0, own(index - 1) - taken(index - 1), 0.0) + If(index < count, own(index) - taken(index), 0.0)).ToArray()
            Dim first = Array.IndexOf(profile.OuterSegments, profile.OuterSegments.Max())
            Dim wide = outer(first)
            Dim corners = {New DPoint(0, 0), New DPoint(wide, 0), New DPoint(wide, width), New DPoint(0, width)}
            result.Outline.AddRange(Enumerable.Range(0, 4).Select(Function(index) DraftCurve.Line(corners(index), corners((index + 1) Mod 4))))
            result.Root = New DPoint(wide / 2, width / 2)
            For Each forward In {True, False}
                Dim a = If(forward, corners(1), corners(3)), b = If(forward, corners(2), corners(0))
                Dim index = first
                Do While If(forward, index < count, index > 0)
                    Dim bend = If(forward, index, index - 1)
                    index += If(forward, 1, -1)
                    result = result.WithFlange(a, b, outer(index), profile.Angles(bend), radius(bend), profile.Ups(bend), inside:=True)
                    Dim frame = result.Frames()(result.Flanges.Last().Id)
                    a = frame.P0 + frame.Depth * frame.N
                    b = a + frame.Length * frame.U
                Loop
            Next
            result.Fold("")
            Return result
        End Function

        ''' <summary>Paigale jääb suurim tasane osa: selle keskelt võetakse punkt.</summary>
        Private Sub RootInFlat()
            If Marks.Count = 0 Then Return
            Dim folded = Fold("")
            Dim largest = folded.Walls.OrderByDescending(Function(wall) Math.Abs(DraftContours.SignedArea(wall.Loops(0).Select(AddressOf CurveOf).ToList()))).First()
            Dim ring = DraftContours.Ordered(largest.Loops(0).Select(AddressOf CurveOf).ToList())
            If ring IsNot Nothing Then Root = InnerSpot(ring)
        End Sub

        ''' <summary>Lahtilaotuse DXF: lõikekontuur ja avad kihil 0, painded kihtidel Bend Lines Up / Down, nurk, raadius ja paksus tekstina.
        ''' withFactor: K-tegur kirjutatakse alati (muidu ainult siis, kui see erineb vaikimisi tegurist).</summary>
        Public Function ToDxf(textHeight As Double, Optional withFactor As Boolean = False) As netDxf.DxfDocument
            Dim flat = Flatten()
            If flat.Problem <> "" Then Throw New InvalidDataException(flat.Problem)
            Dim round = Function(cut As List(Of DraftCurve)) cut.Count = 1 AndAlso cut(0).IsCircle
            ' Laotus on tehtud selle K-teguriga: kirjutatakse joonisele, et Painutus ja 3D arvutaksid samad välismõõdud tagasi.
            Dim own = withFactor OrElse Math.Abs(KFactor - BentSolidStep.KFactor) > 0.0005 OrElse flat.Marks.Any(Function(mark) ClosedHem.IsHem(mark.Angle))
            Dim marks_ = flat.Marks.Select(Function(mark) New DrawingBendMark With {.X1 = mark.X1, .Y1 = mark.Y1, .X2 = mark.X2, .Y2 = mark.Y2, .Angle = mark.Angle, .Up = mark.Up,
                                               .Radius = mark.Radius, .Length = mark.Length, .Zone = mark.Zone, .KFactor = If(own, KFactor, Double.NaN)}).ToList()
            Return FlatSketch.BendLayerDxf(flat.Outline.SelectMany(Function(curve) If(curve.IsCircle, {curve.Part(0, 0.5), curve.Part(0.5, 1)}, {curve})).Select(AddressOf Segment),
                flat.Cutouts.Where(round).Select(Function(cut) New FlatBlank.Hole With {.X = cut(0).Center.X, .Y = cut(0).Center.Y, .Diameter = 2 * cut(0).Radius}),
                flat.Cutouts.Where(Function(cut) Not round(cut)).Select(Function(cut) cut.Select(AddressOf Segment).ToList()), marks_, Thickness, textHeight)
        End Function

        ''' <summary>Detaili K-tegur tööriista järgi: kõige sagedasem siseraadius (radii) ja tööriista mahaarvamine; kui see on tööriista enda
        ''' raadius (toolRadius) või mahaarvamist ei ole, siis toolFactor. deduction: 90° painde mahaarvamine selle siseraadiusega.
        ''' 1.44.1: valtsitud (sammudega painutatud) suur raadius tööriista ei määra; kui teisi ei ole, kehtib vaikimisi tegur.</summary>
        Public Shared Function NeutralFor(radii As IEnumerable(Of Double), thickness As Double, toolRadius As Double, toolFactor As Double, deduction As Func(Of Double, Double)) As Double
            Dim given = radii.Where(Function(value) value > 0).ToList(), pressed = given.Where(Function(value) Not IsRolled(value, thickness)).ToList()
            If given.Count > 0 AndAlso pressed.Count = 0 Then Return BentSolidStep.KFactor
            Dim common = pressed.GroupBy(Function(value) Math.Round(value, 3)).OrderByDescending(Function(same) same.Count()).ThenBy(Function(same) same.Key).FirstOrDefault()
            If common Is Nothing OrElse deduction Is Nothing OrElse Not (toolFactor > 0) OrElse Math.Abs(common.Key - toolRadius) < 0.006 Then Return toolFactor
            Dim taken = deduction(common.Key)
            Return If(taken > 0, KFactorFor(taken, common.Key, thickness), toolFactor)
        End Function

        ''' <summary>Siseraadius on nii suur, et paine tehakse pingis sammudega (sama piir, mis Painutuses).</summary>
        Public Shared Function IsRolled(radius As Double, thickness As Double) As Boolean
            Return thickness > 0 AndAlso radius > SheetMetalModel.RolledRadiusFactor * thickness
        End Function

        ''' <summary>K-tegur, mille korral 90° painde mahaarvamine on just see arv (tööriistast või tabelist).</summary>
        Public Shared Function KFactorFor(deduction As Double, radius As Double, thickness As Double) As Double
            Dim zone = 2 * (radius + thickness) - deduction
            Return Math.Max(0.1, Math.Min(0.6, (zone / (Math.PI / 2) - radius) / thickness))
        End Function

        ''' <summary>Kogu lehe pindala (üks pool, lahtilaotuses).</summary>
        Public Function FlatArea() As Double
            Dim flat = Flatten()
            Return Math.Abs(DraftContours.SignedArea(flat.Outline)) - flat.Cutouts.Sum(Function(cut) If(cut.Count = 1 AndAlso cut(0).IsCircle, Math.PI * cut(0).Radius ^ 2, Math.Abs(DraftContours.SignedArea(cut))))
        End Function
    End Class
End Namespace
