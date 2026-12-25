Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

''' <summary>STEP-mudeli painutamine 3D-s sammhaaval (1.24.0, SolidFold): mitmes suunas painutatud detaili simulatsioon.
''' Kontrollib kolme asja, mis peavad kehtima igal detailil: (1) kõik painded tehtud = mudel täpselt nii, nagu failis;
''' (2) kõik painded sirged = lame leht, mille gabariit on sama mis lahtilaotusel samas teljestikus (Unfolder, sama neutraalkiu
''' tegur); (3) järjekorra samm: varasemad painded valmis, käsil olev osaliselt, hilisemad sirged. Näidisdetailid tehakse siin
''' Joonestuse lahtilaotusest (kandik eri kõrguste ja suundadega, tagasipööre), kliendi faile ei kasutata.</summary>
Friend Module SolidFoldRegression
    Private Function Bent(folder As String, name As String, thickness As Double, width As Double, height As Double,
                          bends As IEnumerable(Of SketchBend), holes As IEnumerable(Of SketchHole)) As SheetMetalModel
        Dim sketch As New FlatSketch With {.Name = name, .Thickness = thickness, .DefaultRelief = SketchRelief.Square}
        sketch.SetRectangle(width, height)
        sketch.Bends.AddRange(bends)
        If holes IsNot Nothing Then sketch.Holes.AddRange(holes)
        sketch.RefreshCorners()
        Dim built = sketch.Build()
        If built.Problem <> "" Then Throw New Exception("Näidise laotus (" & name & "): " & built.Problem)
        Dim flatFile = Path.Combine(folder, name & ".dxf")
        sketch.Save(flatFile, True)
        Dim sheet = DrawingSheetBends.Read(flatFile)
        For Each mark In sheet.Marks
            If Double.IsNaN(mark.Radius) Then mark.Radius = thickness
        Next
        Dim solidFile = Path.Combine(folder, name & ".step")
        BentSolidStep.Write(solidFile, name, sheet.Blank.Contour, sheet.Blank.Holes, sheet.Marks, thickness, New BentSolidReport With {.SimplifyCorners = True}, sheet.Blank.Cutouts)
        Return SheetMetalModel.Load(solidFile)
    End Function

    ' 1.39.1: kitsas sein, mille kõrval on leevendus ja mis on plaadi servast seespool. Kontuuri esimene serv on siis painde keskjoonest
    ' teisel pool ja sein volditi vale joone ümber (mõõdud läksid mõne mm võrra valeks).
    Private Sub NarrowWall(folder As String)
        Dim corners = {(0.0, 0.0), (1.5, 0.0), (1.5, 2.1), (2.0, 2.1), (2.0, -18.63), (200.0, -18.63), (200.0, 120.0), (0.0, 120.0)}
        Dim radius = 0.8, thickness = 0.8, zone = Math.PI / 2 * (radius + BentSolidStep.KFactor * thickness)
        Dim contour = Enumerable.Range(0, corners.Length).Select(Function(k) DrawSegment.Line(corners(k).Item1, corners(k).Item2, corners((k + 1) Mod corners.Length).Item1, corners((k + 1) Mod corners.Length).Item2)).ToList()
        Dim marks = {New DrawingBendMark With {.X1 = 2, .Y1 = 1.6 - zone / 2, .X2 = 200, .Y2 = 1.6 - zone / 2, .Angle = 90, .Up = True, .Radius = radius, .Length = 198}}
        Dim solidFile = Path.Combine(folder, "kitsas-sein.step")
        BentSolidStep.Write(solidFile, "kitsas", contour, New List(Of FlatBlank.Hole)(), marks, thickness)
        Dim view = StepMesh.FromStep(StepFile.Load(solidFile))
        Dim high = 1.6 + 18.63 + 1.6 - zone
        If Math.Abs(view.SizeX - 200) > 0.01 OrElse Math.Abs(view.SizeY - 120) > 0.01 OrElse Math.Abs(view.SizeZ - high) > 0.01 Then
            Throw New Exception("Kitsas sein leevenduse kõrval: " & view.SizeX.ToString("0.###") & " x " & view.SizeY.ToString("0.###") & " x " & view.SizeZ.ToString("0.###") & ", ootus 200 x 120 x " & high.ToString("0.###"))
        End If
    End Sub

    Private Function Line(x1 As Double, y1 As Double, x2 As Double, y2 As Double, up As Boolean, angle As Double) As SketchBend
        Return New SketchBend With {.X1 = x1, .Y1 = y1, .X2 = x2, .Y2 = y2, .Up = up, .Angle = angle}
    End Function

    ' Suurim vahe kahe sama võrgu nurkade vahel.
    Private Function Gap(first As List(Of MeshQuad), second As List(Of MeshQuad)) As Double
        If first.Count <> second.Count Then Return Double.MaxValue
        Dim worst = 0.0
        For i = 0 To first.Count - 1
            For c = 0 To first(i).Corners.Length - 1
                Dim a = first(i).Corners(c), b = second(i).Corners(c)
                worst = Math.Max(worst, Math.Sqrt((a.X - b.X) ^ 2 + (a.Y - b.Y) ^ 2 + (a.Z - b.Z) ^ 2))
            Next
        Next
        Return worst
    End Function

    Private Sub CheckPart(name As String, model As SheetMetalModel, bendCount As Integer)
        If model.Bends.Count <> bendCount Then Throw New Exception(name & ": mudelis peab olema " & bendCount & " painet, on " & model.Bends.Count)
        Dim problem As String = Nothing
        Dim fold = SolidFold.Create(model, problem)
        If fold Is Nothing Then Throw New Exception(name & ": mudelit peab saama sammhaaval painutada. " & problem)
        Dim solid = StepMesh.Build({model.Solid}).ViewQuads()
        ' (1) Kõik painded tehtud = mudel.
        Dim done = Gap(fold.Frame(Nothing), solid)
        If done > 0.000001 Then Throw New Exception(name & ": valmis olek peab olema mudel ise, vahe " & done)
        ' (2) Kõik sirged = lame leht lahtilaotuse gabariidiga (juurääre teljestikus, vaate teljestik x, z, −y tagasi mudelisse).
        If fold.FlatError > 0.01 Then Throw New Exception(name & ": sirgeks laotatud mudel peab jääma tasapinda, kõrvalekalle " & fold.FlatError)
        Dim flat = fold.Frame(New Double(fold.BendCount - 1) {})
        Dim root = model.Flanges.OrderByDescending(Function(f) f.Area).First()
        Dim origin = root.Face.Frame.Origin, axisU = root.Face.Frame.X, axisV = root.Normal.Cross(axisU)
        Dim points = flat.SelectMany(Function(quad) quad.Corners).Select(Function(p) New V3(p.X, -p.Z, p.Y) - origin).ToList()
        Dim pattern = Unfolder.Unfold(model, Function(angle, radius) angle * Math.PI / 180 * (radius + 0.45 * model.Thickness))
        Dim sides = {points.Min(Function(p) p.Dot(axisU)) - pattern.MinX, points.Max(Function(p) p.Dot(axisU)) - pattern.MaxX,
                     points.Min(Function(p) p.Dot(axisV)) - pattern.MinY, points.Max(Function(p) p.Dot(axisV)) - pattern.MaxY}
        If sides.Any(Function(side) Math.Abs(side) > 0.05) Then
            Throw New Exception(name & ": lameda oleku gabariit peab olema sama mis lahtilaotusel, vahed " & String.Join(" / ", sides.Select(Function(side) side.ToString("0.###"))))
        End If
        ' (3) Järjekorra samm: tagurpidi järjekorras teine samm poole peal.
        Dim order = Enumerable.Range(0, fold.BendCount).Reverse().ToList()
        Dim stage = fold.StageFractions(order, 1, 0.5)
        For stepIndex = 0 To order.Count - 1
            Dim expected = If(stepIndex < 1, 1.0, If(stepIndex = 1, 0.5, 0.0))
            If Math.Abs(stage(order(stepIndex)) - expected) > 0.000001 Then Throw New Exception(name & ": sammu osad on valed (samm " & (stepIndex + 1) & ").")
        Next
        If fold.StageFractions(order, -1, 0).Any(Function(part) part <> 1) Then Throw New Exception(name & ": samm −1 tähendab valmis detaili.")
        If bendCount > 1 Then
            Dim half = fold.Frame(stage)
            If Gap(half, solid) < 1 OrElse Gap(half, flat) < 1 Then Throw New Exception(name & ": poolik samm peab erinema nii valmis kui ka lamedast olekust.")
            If half.SelectMany(Function(quad) quad.Corners).Any(Function(p) Not (Double.IsFinite(p.X) AndAlso Double.IsFinite(p.Y) AndAlso Double.IsFinite(p.Z))) Then Throw New Exception(name & ": pooliku sammu võrgus on vigane punkt.")
        End If
        ' Ümbris katab valmis ja lameda oleku.
        Dim box = fold.Envelope(order)
        For Each p In solid.Concat(flat).SelectMany(Function(quad) quad.Corners)
            If p.X < box.Low.X - 0.001 OrElse p.Y < box.Low.Y - 0.001 OrElse p.Z < box.Low.Z - 0.001 OrElse p.X > box.High.X + 0.001 OrElse p.Y > box.High.Y + 0.001 OrElse p.Z > box.High.Z + 0.001 Then
                Throw New Exception(name & ": liikumise ümbris peab katma valmis ja lameda oleku.")
            End If
        Next
        ' Painde märgistus: iga painde ribal on nelinurki selle painde numbriga.
        Dim tagged = fold.Frame(Nothing, Function(bendIndex) bendIndex + 100)
        For bendIndex = 0 To fold.BendCount - 1
            Dim wanted = bendIndex + 100
            If Not tagged.Any(Function(quad) quad.BendIndex = wanted) Then Throw New Exception(name & ": painde " & (bendIndex + 1) & " ribal ei ole märgistatud pindu.")
        Next
        If fold.Frame(Nothing).Any(Function(quad) quad.BendIndex <> -1) Then Throw New Exception(name & ": ilma märgistuseta ei tohi pindadel painde numbrit olla.")
    End Sub

    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "Voltimine-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            NarrowWall(folder)
            ' Kandik eri kõrguste, nurkade ja suundadega (ei ole peegelsümmeetriline) ning avaga.
            CheckPart("kandik", Bent(folder, "kandik", 1.5, 260, 180,
                                     {Line(0, 15, 260, 15, True, 90), Line(0, 140, 260, 140, False, 90), Line(20, 0, 20, 180, True, 120), Line(210, 0, 210, 180, True, 90)},
                                     {New SketchHole With {.X = 60, .Y = 60, .Diameter = 12}}), 4)
            ' Kaks ristuvat painet eri nurgaga (kasutaja juhtum 23.12.2026 Joonestusest).
            CheckPart("nurk", Bent(folder, "nurk", 2, 300, 200, {Line(0, 40, 300, 40, True, 90), Line(30, 0, 30, 200, False, 60)}, Nothing), 2)
            ' Kinnipressitud tagasipööre ja paine teisele poole.
            CheckPart("tagasipööre", Bent(folder, "tagasipoore", 1, 200, 100, {Line(0, 12, 200, 12, True, 180), Line(0, 70, 200, 70, False, 90)}, Nothing), 2)
            ' Üks paine.
            CheckPart("üks paine", Bent(folder, "yks", 2, 200, 100, {Line(0, 30, 200, 30, True, 90)}, Nothing), 1)
            ' Mudel ilma paineteta: sammhaaval näidata ei ole midagi, põhjus öeldakse välja.
            Dim problem As String = Nothing
            If SolidFold.Create(Nothing, problem) IsNot Nothing OrElse problem = "" Then Throw New Exception("Mudelita peab tulema põhjus, mitte simulatsioon.")
            Console.WriteLine("PASS: STEP-mudeli painutamine 3D-s sammhaaval: valmis olek = mudel, lame olek = lahtilaotuse gabariit, järjekorra sammud, ümbris ja painde märgistus (kandik, ristuvad painded, tagasipööre, üks paine).")
        Finally
            Try
                Directory.Delete(folder, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub
End Module
