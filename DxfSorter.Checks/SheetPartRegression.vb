Imports DxfSorter.Bending
Imports DxfSorter.Drafting
Imports DxfSorter.StepImport

''' <summary>1.40.0: Joonestuse 3D lehtdetail – seinad servade küljes, avad seintes, serva tõmbamine; STEP loetakse tagasi ja laotatakse lahti.</summary>
Friend Module SheetPartRegression
    Private Function P(x As Double, y As Double) As DPoint
        Return New DPoint(x, y)
    End Function

    Private Sub Near(what As String, found As Double, expected As Double, Optional tolerance As Double = 0.001)
        If Double.IsNaN(found) OrElse Math.Abs(found - expected) > tolerance Then Throw New Exception($"Lehtdetail: {what}: {found.ToString("0.#####", Globalization.CultureInfo.InvariantCulture)}, ootus {expected.ToString("0.#####", Globalization.CultureInfo.InvariantCulture)}.")
    End Sub

    Private Sub Ensure(what As String, ok As Boolean)
        If Not ok Then Throw New Exception("Lehtdetail: " & what)
    End Sub

    Private Function Box(x0 As Double, y0 As Double, x1 As Double, y1 As Double) As List(Of DraftCurve)
        Return New List(Of DraftCurve) From {DraftCurve.Line(P(x0, y0), P(x1, y0)), DraftCurve.Line(P(x1, y0), P(x1, y1)), DraftCurve.Line(P(x1, y1), P(x0, y1)), DraftCurve.Line(P(x0, y1), P(x0, y0))}
    End Function

    ' STEP-i mõõdud ja lahtilaotus tagasi loetuna.
    Private Function Read(part As SheetPart, ByRef fold As FoldedSheet) As (Size As Double(), Flat As FlatPattern, Faces As Integer)
        Dim file = IO.Path.Combine(IO.Path.GetTempPath(), "leht-" & Guid.NewGuid().ToString("N") & ".step")
        Try
            fold = part.Fold(file)
            Dim source = StepFile.Load(file)
            Dim view = StepMesh.FromStep(source)
            Dim model = SheetMetalModel.FromStep(source)
            Dim flat = Unfolder.Unfold(model, Unfolder.KFactorAllowance(part.Thickness, part.KFactor))
            Return ({view.SizeX, view.SizeY, view.SizeZ}, flat, view.Faces)
        Finally
            If IO.File.Exists(file) Then IO.File.Delete(file)
        End Try
    End Function

    ' Tööriista K-teguriga tehtud laotus joonisele ja tagasi: välismõõdud peavad jääma samaks (kontrollija leid 25.12.2026: 71,72 → 71,16).
    Private Sub FlatFactor()
        For Each hemmed In {False, True}
            For Each factor In {0.33, BentSolidStep.KFactor}
                Dim part = SheetPart.Plate(Box(0, 0, 120, 60), {}, 3)
                part.KFactor = factor
                part = part.WithFlange(P(120, 0), P(120, 60), 40, 90, 2.4, True)
                If hemmed Then part = part.WithFlange(P(0, 60), P(0, 0), 14, 180, 0.1, True, inside:=True)
                Dim fold As FoldedSheet = Nothing
                Dim before = Read(part, fold).Size
                Dim drawn = IO.Path.Combine(IO.Path.GetTempPath(), "laotus-" & Guid.NewGuid().ToString("N") & ".dxf"), solid = IO.Path.ChangeExtension(drawn, ".step")
                Try
                    part.ToDxf(2.5).Save(drawn)
                    Dim sheet = DrawingSheetBends.Read(drawn)
                    Ensure("K-tegur joonisel", sheet.Marks.Count = part.Flatten().Marks.Count AndAlso sheet.Marks.All(Function(mark) If(factor < 0.4 OrElse hemmed, Math.Abs(mark.KFactor - factor) < 0.0001, Double.IsNaN(mark.KFactor))))
                    Ensure("180° loetakse tagasi", sheet.Marks.Any(Function(mark) mark.Angle = 180) = hemmed)
                    ' Painutuse tee: STEP loetud märkidest.
                    BentSolidStep.Write(solid, "proov", sheet.Blank.Contour, sheet.Blank.Holes, sheet.Marks, 3)
                    Dim view = StepMesh.FromStep(StepFile.Load(solid))
                    Dim after = {view.SizeX, view.SizeY, view.SizeZ}.OrderBy(Function(size) size).ToArray(), was = before.OrderBy(Function(size) size).ToArray()
                    ' Joonestuse tee: „Volditud 3D“ samast failist.
                    Dim again = Read(SheetPart.FromDrawing(drawn, 3, 2.4), fold).Size.OrderBy(Function(size) size).ToArray()
                    For k = 0 To 2
                        Near("laotusest tagasi Painutusse, mõõt " & k.ToString() & If(hemmed, " (äärepaine)", ""), after(k), was(k), 0.01)
                        Near("laotusest tagasi 3D-sse, mõõt " & k.ToString() & If(hemmed, " (äärepaine)", ""), again(k), was(k), 0.01)
                    Next
                Finally
                    If IO.File.Exists(drawn) Then IO.File.Delete(drawn)
                    If IO.File.Exists(solid) Then IO.File.Delete(solid)
                End Try
            Next
        Next
    End Sub

    Private Function Carried(ParamArray holes As DraftCurve()) As SheetPart
        Dim part = SheetPart.Plate(Box(0, 0, 200, 100), holes.Select(Function(hole) New List(Of DraftCurve) From {hole}), 2)
        part.Marks.Add(New DrawingBendMark With {.X1 = 0, .Y1 = 30, .X2 = 200, .Y2 = 30, .Angle = 90, .Up = True, .Radius = 1, .Length = 200})
        part.Root = P(100, 80)
        Return part
    End Function

    ' Joonisest või STEP-ist kaasa tulnud painded (Marks) ja avad nende kõrval (kontrollija leiud 25.12.2026).
    Private Sub CarriedBends()
        ' Ava painde peal: kehas seda ei ole, aga see on teada ja piirjoon on alles.
        Dim plain = Carried().Fold(""), over = Carried(DraftCurve.Circle(P(100, 30), 5)).Fold("")
        Ensure("ava painde alas on teada", plain.Skipped = 0 AndAlso over.Skipped = 1)
        Ensure("ava piirjoon on alles", over.Lines.Count > plain.Lines.Count)
        Ensure("ava painde kõrval on kehas", Carried(DraftCurve.Circle(P(100, 38), 4)).Fold("").Skipped = 0)
        ' Suurem raadius või paksus viiks ava painde alla: arvutus annab detaili, millel ava on kadunud (Joonestus keeldub).
        Dim near_ = Carried(DraftCurve.Circle(P(100, 38), 4))
        Dim wide = near_.Restocked(2, near_.KFactor, 5)
        Ensure("ava läheks painde alla", wide Is Nothing OrElse wide.Fold("").Skipped = 1)
        ' Uus ava painde alale: keeldub, ka siis, kui ava ainult riivab ala või on kaldu kaarena.
        Dim problem = ""
        Ensure("uus ava painde peal", Carried().WithCutout({DraftCurve.Circle(P(100, 37), 6)}, problem) Is Nothing AndAlso problem <> "")
        Ensure("uus suur ava riivab painet", Carried().WithCutout({DraftCurve.Circle(P(100, 62), 31)}, problem) Is Nothing)
        Ensure("uus ava painde kõrval", Carried().WithCutout({DraftCurve.Circle(P(100, 45), 6)}, problem) IsNot Nothing)
        ' Kahe otsaga pilu üle painde: nurgad on kummalgi pool, ala sees ei ole ühtegi tippu.
        Ensure("pilu üle painde", Carried().WithCutout(Box(90, 20, 110, 40), problem) Is Nothing)
        ' Samad arvud: midagi ei muutu.
        Near("ümberarvutus samade arvudega", near_.Restocked(2, near_.KFactor, Nothing).FlatArea(), near_.FlatArea(), 0.0001)
        ' Kinnipressitud äär jääb kinni, kui paksus ja tööriista raadius muutuvad.
        Dim hem = SheetPart.Plate(Box(0, 0, 200, 100), {}, 2).WithFlange(P(200, 0), P(200, 100), 12, 180, 0.1, True, inside:=True)
        Dim side = hem.WithFlange(P(0, 100), P(0, 0), 30, 90, 1.1, True)
        Dim thicker = side.Restocked(3, 0.45, 1.76)
        Ensure("äärepaine jääb kinni", thicker.Flanges(0).Radius = 0.1 AndAlso thicker.Flanges(1).Radius = 1.76)
    End Sub

    Public Sub Run()
        Dim plate = SheetPart.Plate(Box(0, 0, 100, 60), {New List(Of DraftCurve) From {DraftCurve.Circle(P(50, 30), 10)}}, 2)
        Ensure("plaat tehti", plate IsNot Nothing AndAlso plate.Outline.Count = 4)
        Dim fold As FoldedSheet = Nothing
        Dim found = Read(plate, fold)
        Near("plaadi laius", found.Size(0), 100) : Near("plaadi paksus", found.Size(2), 2)
        Ensure("plaadi servad", fold.Edges.Count = 4 AndAlso fold.Walls.Count = 1)
        ' Üks sein üles: välismõõdud. Paine algab põhiplaadi servast, seina välispind on servast raadiuse ja paksuse võrra väljas.
        Dim one = plate.WithFlange(P(100, 0), P(100, 60), 30, 90, 1.5, True)
        found = Read(one, fold)
        Near("seinaga laius", found.Size(0), 100 + 1.5 + 2) : Near("seina kõrgus väljast", found.Size(2), 30)
        Ensure("kaks seina ja üks paine", fold.Walls.Count = 2 AndAlso fold.Bends.Count = 1)
        Dim zone = Math.PI / 2 * (1.5 + 0.45 * 2)
        Near("lahtilaotuse laius", Math.Max(found.Flat.Width, found.Flat.Height), 100 + zone + 30 - 3.5, 0.01)
        Near("lahtilaotus samast kirjeldusest", one.Flatten().Outline.Max(Function(curve) curve.A.X), 100 + zone + 26.5)
        ' Alla ja teine nurk.
        Dim down = plate.WithFlange(P(0, 60), P(0, 0), 25, 45, 2, False)
        found = Read(down, fold)
        Near("45° alla", found.Size(2), 2 + (2 + 2) * (1 - Math.Cos(Math.PI / 4)) - 2 * 0 + (25 - 4 * Math.Tan(Math.PI / 8)) * Math.Sin(Math.PI / 4) + 0, 1.5)
        ' Karp: neli seina.
        Dim box4 = plate
        For Each side In plate.Outline.ToList()
            box4 = box4.WithFlange(side.A, side.B, 20, 90, 1, True)
        Next
        found = Read(box4, fold)
        Near("karbi laius", found.Size(0), 106) : Near("karbi pikkus", found.Size(1), 66) : Near("karbi kõrgus", found.Size(2), 20)
        Ensure("karbil 4 painet", fold.Bends.Count = 4)
        ' Sein seina otsas: Z-profiil ja sein seina külje peal.
        Dim top = fold.Edges
        Dim lip = one.WithFlange(P(100 + zone + 26.5, 0), P(100 + zone + 26.5, 60), 15, 90, 1.5, True)
        found = Read(lip, fold)
        Near("U-profiili kõrgus", found.Size(2), 30 + 0 + 1.5 + 2)
        Ensure("teine sein on esimese küljes", lip.Flanges(1).Parent = 1)
        Dim taller = lip.Changed(1, Sub(wall) wall.Height = 50)
        Near("kõrguse muutmine viib otsasoleva seina kaasa", Read(taller, fold).Size(2), 53.5)
        ' Osaline sein: 10 mm servade otstest.
        Dim part = plate.WithFlange(P(100, 0), P(100, 60), 30, 90, 1.5, True, 10, 15)
        found = Read(part, fold)
        Near("osalise seina kõrgus", found.Size(2), 30)
        Ensure("osaline sein: paine 35 mm", Math.Abs(part.Flatten().Marks(0).Length - 35) < 0.001)
        ' Ava seinas läheb seinaga kaasa.
        Dim problem = ""
        Dim holed = one.WithCutout({DraftCurve.Circle(P(100 + zone + 15, 30), 4)}, problem)
        Ensure("ava seinas: " & problem, holed IsNot Nothing AndAlso holed.Cutouts(1).Owner = 1)
        Dim place = holed.Flatten().Cutouts(1)(0).Center
        Near("ava koht X", place.X, 100 + zone + 15) : Near("ava koht Y", place.Y, 30)
        Read(holed, fold)
        Ensure("ava painde peal keelatud", one.WithCutout({DraftCurve.Circle(P(102, 30), 4)}, problem) Is Nothing AndAlso problem <> "")
        Ensure("ava üle serva keelatud", one.WithCutout({DraftCurve.Circle(P(0, 30), 4)}, problem) Is Nothing AndAlso problem <> "")
        ' Serva tõmbamine.
        Dim wide = one.Pulled(P(100, 60), P(0, 60), 20)
        Near("põhiplaat laiemaks, sein kaasa", Read(wide, fold).Size(1), 80)
        Near("seina riba ka laiem", wide.Flatten().Marks(0).Length, 80)
        Dim longer = one.Pulled(P(100 + zone + 26.5, 0), P(100 + zone + 26.5, 60), 5)
        Near("seina otsa tõmbamine", Read(longer, fold).Size(2), 35)
        ' Vastavus ruumiga: seina punkt tagasi lahtilaotusse.
        Read(one, fold)
        Dim wallIndex = fold.Walls.FindIndex(Function(wall) wall.Path.Count = 1)
        Dim spot = fold.Walls(wallIndex).Place(100 + zone + 26.5, 30, 0)
        Near("seina ots ruumis Z", spot(2), 30) : Near("seina ots ruumis Y", spot(1), 30)
        Dim back = fold.Walls(wallIndex).Flat(spot)
        Near("tagasi X", back(0), 100 + zone + 26.5) : Near("tagasi kõrgus", back(2), 0)
        ' Põhiplaat jääb paigale ka siis, kui sein on sellest suurem.
        Dim small = SheetPart.Plate(Box(0, 0, 20, 20), Array.Empty(Of List(Of DraftCurve))(), 1).WithFlange(P(20, 0), P(20, 20), 200, 90, 1, True)
        Read(small, fold)
        Ensure("väike põhiplaat jääb paigale", fold.Walls.Any(Function(wall) wall.Path.Count = 0 AndAlso Math.Abs(wall.Normal(2) - 1) < 0.0001 AndAlso Math.Abs(wall.Origin(2)) < 0.0001))
        ' "Sees" sein: plaadi välismõõt jääb samaks.
        Dim inner = plate.WithFlange(P(100, 0), P(100, 60), 30, 90, 1.5, True, inside:=True)
        found = Read(inner, fold)
        Near("sees: laius ei muutu", found.Size(0), 100) : Near("sees: kõrgus", found.Size(2), 30)
        Near("sees: lahtilaotus", Math.Max(found.Flat.Width, found.Flat.Height), 100 - 3.5 + zone + 26.5, 0.01)
        Dim tub = plate
        For Each side In plate.Outline.ToList()
            tub = tub.WithFlange(side.A, side.B, 20, 90, 1, True, inside:=True)
        Next
        found = Read(tub, fold)
        Near("karp sees: laius", found.Size(0), 100) : Near("karp sees: pikkus", found.Size(1), 60) : Near("karp sees: kõrgus", found.Size(2), 20)
        Dim narrow = plate.WithFlange(P(100, 0), P(100, 60), 30, 90, 1.5, True, 10, 10, True)
        found = Read(narrow, fold)
        Near("sees ja kitsam: laius", found.Size(0), 100)
        Near("sees ja kitsam: kõrgus", found.Size(2), 30) : Near("sees ja kitsam: pikkus", found.Size(1), 60)
        ' Kitsas sein iga külje peal: volditakse oma painde ümber (vanema osa pool leitakse painde servast).
        For Each side In plate.Outline.ToList()
            found = Read(plate.WithFlange(side.A, side.B, 25, 90, 1.5, True, 6, 9, True), fold)
            Near("kitsas sein: laius", found.Size(0), 100) : Near("kitsas sein: pikkus", found.Size(1), 60) : Near("kitsas sein: kõrgus", found.Size(2), 25)
        Next
        ' Tööriista vahetus oma detailil: ava kaugus seina välispinnast ja välismõõdud jäävad.
        Dim pierced = inner.WithCutout({DraftCurve.Circle(P(100 - 3.5 + zone + 26.5 - 10, 30), 3)}, "")
        Dim swapped = pierced.Restocked(2, 0.33, 0.8)
        found = Read(swapped, fold)
        Near("tööriista vahetus: laius", found.Size(0), 100) : Near("tööriista vahetus: kõrgus", found.Size(2), 30)
        Dim end_ = swapped.Flatten().Outline.Max(Function(curve) curve.A.X)
        Near("tööriista vahetus: ava kaugus otsast", end_ - swapped.Flatten().Cutouts(1)(0).Center.X, 10)
        Dim channel = inner.WithFlange(P(100 - 3.5 + zone + 26.5, 0), P(100 - 3.5 + zone + 26.5, 60), 15, 90, 1.5, True, inside:=True)
        found = Read(channel, fold)
        Near("sees U-profiil: laius", found.Size(0), 100) : Near("sees U-profiil: kõrgus", found.Size(2), 30)
        ' Pinnatükid: kogu keha pind kolmnurkadest (pealt, alt, küljed) ja joonte otsad pinnal.
        Read(holed, fold)
        Dim area = Function(patches As IEnumerable(Of FoldedSheet.Patch)) patches.Sum(Function(patch)
                                                                                          Dim total = 0.0
                                                                                          For k = 0 To patch.Triangles.Count - 1 Step 3
                                                                                              Dim a = patch.Points(patch.Triangles(k)), b = patch.Points(patch.Triangles(k + 1)), c = patch.Points(patch.Triangles(k + 2))
                                                                                              Dim u = {b(0) - a(0), b(1) - a(1), b(2) - a(2)}, v = {c(0) - a(0), c(1) - a(1), c(2) - a(2)}
                                                                                              total += Math.Sqrt((u(1) * v(2) - u(2) * v(1)) ^ 2 + (u(2) * v(0) - u(0) * v(2)) ^ 2 + (u(0) * v(1) - u(1) * v(0)) ^ 2) / 2
                                                                                          Next
                                                                                          Return total
                                                                                      End Function)
        Near("seina pind", area(fold.Patches.Where(Function(patch) patch.Top AndAlso Not patch.Rim AndAlso patch.WallIndex >= 0)), (100 + 26.5) * 60 - Math.PI * 100 - Math.PI * 16, 2.5)
        Near("painde sisepind", area(fold.Patches.Where(Function(patch) patch.Top AndAlso Not patch.Rim AndAlso patch.BendIndex >= 0)), Math.PI / 2 * 1.5 * 60, 1)
        Near("painde välispind", area(fold.Patches.Where(Function(patch) Not patch.Top AndAlso Not patch.Rim AndAlso patch.BendIndex >= 0)), Math.PI / 2 * 3.5 * 60, 1)
        Ensure("sirged servad ja avade küljed", fold.Patches.Where(Function(patch) patch.Rim AndAlso patch.Side IsNot Nothing).Count() = 6 AndAlso fold.Patches.Where(Function(patch) patch.LoopIndex > 0).Count() >= 2)
        Ensure("jooned olemas", fold.Lines.Where(Function(row) row.Soft).Count() = 4 AndAlso fold.Lines.Count > 20)
        ' STEP-ist tagasi lehtdetailiks ja lahtilaotus DXF-i kaudu.
        Dim folder = IO.Directory.CreateTempSubdirectory("lehemeister-leht-test-").FullName
        Try
            Dim stepPath = IO.Path.Combine(folder, "a.step"), dxfPath = IO.Path.Combine(folder, "a.dxf")
            holed.Fold(stepPath)
            ' Oma fail: seinad ja avad tulevad kirjeldusest tagasi täpselt samadena.
            Dim own = SheetPart.FromStep(stepPath)
            Ensure("oma STEP: kirjeldus sama", own.Describe() = holed.Describe() AndAlso own.Flanges.Count = 1)
            ' Võõras või muudetud fail: loetakse kujust.
            Dim plainText = IO.File.ReadAllText(stepPath)
            Dim noteAt = plainText.IndexOf("/* Lehemeister", StringComparison.Ordinal)
            Ensure("oma STEP: kirjeldus on päises", noteAt > 0 AndAlso noteAt < 60)
            IO.File.WriteAllText(stepPath, plainText.Replace("ENDSEC;" & vbLf & "END-ISO", "#99999=CARTESIAN_POINT('',(1.,2.,3.));" & vbLf & "ENDSEC;" & vbLf & "END-ISO"))
            Ensure("muudetud fail: kirjeldust ei usuta", SheetPart.Recall(stepPath) Is Nothing)
            IO.File.WriteAllText(stepPath, plainText.Replace(vbLf, vbCrLf))
            Ensure("teiste reavahetustega fail on sama", SheetPart.Recall(stepPath) IsNot Nothing)
            IO.File.WriteAllText(stepPath, plainText.Substring(0, noteAt) & plainText.Substring(plainText.IndexOf("*/", StringComparison.Ordinal) + 3))
            Dim again = SheetPart.FromStep(stepPath)
            Ensure("STEP-ist: üks paine ja kaks ava", again.Marks.Count = 1 AndAlso again.Cutouts.Count = 2 AndAlso Math.Abs(again.Thickness - 2) < 0.001)
            found = Read(again, fold)
            Near("STEP-ist: pindala", again.FlatArea(), holed.FlatArea(), 0.5)
            Ensure("STEP-ist: suurus sama", {103.5, 60.0, 30.0}.All(Function(size) found.Size.Any(Function(one_) Math.Abs(one_ - size) < 0.01)))
            again = again.WithCutout({DraftCurve.Circle(again.Root, 3)}, problem)
            Ensure("STEP-ist: ava saab lisada", again IsNot Nothing AndAlso again.Fold("").Walls.Count = 2)
            holed.ToDxf(3).Save(dxfPath)
            Dim drawn = SheetPart.FromDrawing(dxfPath, 2, 1.5)
            Ensure("DXF-ist: paine ja avad", drawn.Marks.Count = 1 AndAlso drawn.Cutouts.Count = 2 AndAlso drawn.Marks(0).Up AndAlso Math.Abs(drawn.Marks(0).Angle - 90) < 0.01)
            Near("DXF-ist: raadius", drawn.Marks(0).Radius, 1.5) : Near("DXF-ist: pindala", drawn.FlatArea(), holed.FlatArea(), 0.5)
        Finally
            IO.Directory.Delete(folder, True)
        End Try
        ' Tööriista mahaarvamine: K-tegur nii, et 100 + 30 välismõõduga detaili laotus on 130 − mahaarvamine.
        Dim tooled = SheetPart.Plate(Box(0, 0, 100, 60), Array.Empty(Of List(Of DraftCurve))(), 2)
        tooled.KFactor = SheetPart.KFactorFor(3.6, 2.6, 2)
        tooled = tooled.WithFlange(P(100, 0), P(100, 60), 30, 90, 2.6, True, inside:=True)
        Near("mahaarvamine tööriistast", tooled.Flatten().Outline.Max(Function(curve) curve.A.X), 130 - 3.6)
        Read(tooled, fold)
        Near("K-tegur jõuab kehasse", fold.Walls.SelectMany(Function(wall) wall.Loops(0)).Max(Function(segment) segment.X1), 130 - 3.6)
        ' Pooleldi volditud (lahti laotamise liikumine).
        Dim half = one.Fold("", share:=0.5)
        Dim tilted = half.Walls.First(Function(wall) wall.Path.Count = 1)
        Near("poolel teel 45°", tilted.Normal(2), Math.Cos(Math.PI / 4)) : Near("laotatud", one.Unfolded().Fold("").Walls(0).Loops(0).Max(Function(segment) segment.X1), 100 + zone + 26.5)
        ' Nurkade ümardus ja faas: põhiplaadil ja seinal, sein kasvades liigub kaasa.
        Dim eased = one.WithCorner(P(0, 0), 5, False).WithCorner(P(100 + zone + 26.5, 60), 8, True)
        Ensure("ümardus: seinal on oma nurk", eased.Corners.Count = 2 AndAlso eased.Corners(1).Owner = 1)
        Near("ümarduse ja faasi pindala", one.FlatArea() - eased.FlatArea(), 25 * (1 - Math.PI / 4) + 32, 0.001)
        Read(eased, fold)
        Near("kõrgem sein, faas kaasas", eased.Changed(1, Sub(wall) wall.Height = 60).FlatArea() - one.Changed(1, Sub(wall) wall.Height = 60).FlatArea(), -(25 * (1 - Math.PI / 4) + 32), 0.001)
        Near("ümardus tagasi", eased.WithCorner(P(0, 0), 0, False).FlatArea(), one.FlatArea() - 32, 0.001)
        Ensure("liiga suur ümardus", one.WithCorner(P(0, 0), 80, False).Flatten().Problem <> "")
        Ensure("nurgad leitud", one.CornerSpots().Count = 4 AndAlso narrow.CornerSpots().Count >= 6)
        ' Suletud nurgad.
        Dim closed = tub.Copy()
        closed.Joint = SheetPart.CornerJoint.Touch
        found = Read(closed, fold)
        Near("kokku nurk: laius", found.Size(0), 100) : Near("kokku nurk: pikkus", found.Size(1), 60) : Near("kokku nurk: kõrgus", found.Size(2), 20)
        Near("kokku nurk: seinad laiemad", closed.FlatArea() - tub.FlatArea(), 8 * 16.9 * (3 - 2.2), 0.01)
        closed.Joint = SheetPart.CornerJoint.Overlap
        found = Read(closed, fold)
        Near("üle nurk: laius", found.Size(0), 100) : Near("üle nurk: pindala", closed.FlatArea() - tub.FlatArea(), 16.9 * (4 * 3 + 4 * (3 - 2.2)), 0.01)
        Dim corner_ = closed.WithCutout({DraftCurve.Circle(P(1.5, closed.Flatten().Outline.Min(Function(curve) curve.A.Y) + 5), 1)}, problem)
        Ensure("ava seina laiendatud osas: " & problem, corner_ IsNot Nothing AndAlso corner_.Cutouts(corner_.Cutouts.Count - 1).Owner > 0)
        ' Hoidmine kokku pööratud servaga (180°).
        Dim hem = plate.WithFlange(P(100, 0), P(100, 60), 12, 180, 0.2, True, inside:=True)
        found = Read(hem, fold)
        Near("äärepaine: laius", found.Size(0), 100, 0.01) : Near("äärepaine: kõrgus", found.Size(2), 4.4)
        ' Seina välismõõdud ja koht seina välisnurgast.
        Read(channel, fold)
        Dim room = channel.RoomAt(fold, P(50, 30))
        Near("põhiplaadi välismõõt", room.Wide, 100) : Near("põhiplaadi nurk", room.Corner.X, 0)
        room = channel.RoomAt(fold, P(100 - 3.5 + zone + 10, 30))
        Near("seina välismõõt", room.Deep, 30) : Near("seina laius", room.Wide, 60)
        ' Avad: mõõtude muutmine, pikkava, rida ja ring.
        Dim shape = holed.HoleAt(1, P(1, 0), P(0, 1))
        Ensure("ringava tuntud ära", shape.Kind = SheetPart.HoleKind.Round AndAlso Math.Abs(shape.Wide - 8) < 0.001)
        shape.Wide = 12 : shape.Center = shape.Center + P(2, -5)
        Dim altered = holed.WithHoleChanged(1, shape, problem)
        Ensure("ava muudetud: " & problem, altered IsNot Nothing AndAlso altered.Cutouts(1).Owner = 1 AndAlso Math.Abs(altered.Flatten().Cutouts(1)(0).Radius - 6) < 0.001)
        Dim slotted = plate.WithCutout(SheetPart.HoleCurves(SheetPart.HoleKind.Slot, P(20, 15), P(1, 0), P(0, 1), 16, 6), problem)
        Ensure("pikkava", slotted IsNot Nothing AndAlso slotted.HoleAt(1, P(1, 0), P(0, 1)).Kind = SheetPart.HoleKind.Slot)
        Near("pikkava pindala", plate.FlatArea() - slotted.FlatArea(), 60 + Math.PI * 9, 0.001)
        Read(slotted, fold)
        Dim missed = 0
        Dim many = slotted.WithCopies(1, SheetPart.GridMoves(P(1, 0), P(0, 1), 4, 20, 2, 30), missed)
        Ensure($"avade võrk: {many.Cutouts.Count}, vahele {missed}", many.Cutouts.Count = 9 AndAlso missed = 0)
        Read(many, fold)
        Dim ringed = plate.WithCutout({DraftCurve.Circle(P(50, 50), 3)}, problem).WithCopies(1, SheetPart.RingMoves(P(50, 30), 6), missed)
        Ensure("avad ringil", ringed.Cutouts.Count = 7 AndAlso ringed.Flatten().Cutouts.Skip(1).All(Function(cut) Math.Abs(cut(0).Center.DistanceTo(P(50, 30)) - 20) < 0.001))
        ' Peegelpilt: samad mõõdud ja pindala, sein ja ava teisel pool; kaks korda peegeldatud on algne.
        Dim odd = plate.WithFlange(P(100, 0), P(100, 60), 30, 90, 1.5, True, 10, 20, True)
        odd = odd.WithCutout({DraftCurve.Circle(P(100 - 3.5 + zone + 10, 20), 4)}, problem).WithCorner(P(0, 0), 6, False)
        Dim twin = odd.Mirrored()
        Near("peegelpilt: pindala", twin.FlatArea(), odd.FlatArea(), 0.001)
        Dim there = twin.Flatten()
        Near("peegelpilt: ava", there.Cutouts(1)(0).Center.X, 3.5 - zone - 10) : Near("peegelpilt: ava Y", there.Cutouts(1)(0).Center.Y, 20)
        Near("peegelpilt: paine", Math.Min(there.Marks(0).Y1, there.Marks(0).Y2), 10)
        found = Read(twin, fold)
        Near("peegelpilt: laius", found.Size(0), 100) : Near("peegelpilt: kõrgus", found.Size(2), 30)
        Dim lips = channel.Mirrored()
        Read(lips, fold)
        Near("peegelpilt: sein seina otsas", lips.FlatArea(), channel.FlatArea(), 0.001)
        Near("kaks korda peegeldatud", twin.Mirrored().Flatten().Cutouts(1)(0).Center.X, odd.Flatten().Cutouts(1)(0).Center.X)
        ' Kaasa tulnud painded uue raadiuse, paksuse ja nurgaga: välismõõdud jäävad.
        Dim source_ = IO.Path.Combine(IO.Path.GetTempPath(), "leht-" & Guid.NewGuid().ToString("N") & ".step")
        Try
            Dim built = channel.WithCutout({DraftCurve.Circle(P(100 - 3.5 + zone + 10, 30), 4)}, problem)
            built.Fold(source_)
            Dim raw = IO.File.ReadAllText(source_)
            IO.File.WriteAllText(source_, raw.Remove(raw.IndexOf("/*", StringComparison.Ordinal), raw.IndexOf("*/", StringComparison.Ordinal) + 3 - raw.IndexOf("/*", StringComparison.Ordinal)))
            Dim came = SheetPart.FromStep(source_)
            Dim before = Read(came, fold).Size.OrderBy(Function(size) size).ToArray()
            Dim tight = came.Restocked(2, 0.33, 0.8)
            Ensure("uus raadius: detail jäi alles", tight IsNot Nothing)
            Dim after = Read(tight, fold).Size.OrderBy(Function(size) size).ToArray()
            For k = 0 To 2
                Near("uus raadius: mõõt " & k.ToString(), after(k), before(k), 0.002)
            Next
            ' Sama detail otse uue raadiusega.
            Dim direct = SheetPart.Plate(Box(0, 0, 100, 60), {New List(Of DraftCurve) From {DraftCurve.Circle(P(50, 30), 10)}}, 2)
            direct.KFactor = 0.33
            direct = direct.WithFlange(P(100, 0), P(100, 60), 30, 90, 0.8, True, inside:=True)
            Dim far = direct.Flatten().Outline.Max(Function(curve) curve.A.X)
            direct = direct.WithFlange(P(far, 0), P(far, 60), 15, 90, 0.8, True, inside:=True)
            Near("uus raadius: laotus", tight.FlatArea() + Math.PI * 16, direct.FlatArea(), 0.05)
            Dim thick = came.Restocked(3, came.KFactor, 2)
            after = Read(thick, fold).Size.OrderBy(Function(size) size).ToArray()
            For k = 0 To 2
                Near("uus paksus: mõõt " & k.ToString(), after(k), before(k), 0.002)
            Next
            Dim behind = Enumerable.Range(0, 2).First(Function(k) came.Fold("").Walls.Any(Function(wall) wall.Path.Count = 1 AndAlso wall.Path(0) = k))
            Dim bent = came.Rebent(2, came.KFactor, Function(k) came.Marks(k).Radius, Function(k) If(k = behind, 60.0, came.Marks(k).Angle))
            Ensure("uus nurk", bent IsNot Nothing)
            Read(bent, fold)
            Ensure("uus nurk kehas", fold.Bends.Any(Function(bend) Math.Abs(bend.Angle - 60) < 0.001))
            Dim place_ = fold.Walls.First(Function(wall) wall.Path.Count = 1).Loops(0)(0)
            Ensure("kaasa tulnud sein leitud", bent.MarkBehind(fold, bent.Root) = -1)
        Finally
            If IO.File.Exists(source_) Then IO.File.Delete(source_)
        End Try
        CarriedBends()
        FlatFactor()
        ' Vead.
        Ensure("liiga madal sein", plate.WithFlange(P(100, 0), P(100, 60), 2, 90, 1.5, True).Flatten().Problem <> "")
        Ensure("sein ära", lip.Without(1).Flanges.Count = 0)
        Console.WriteLine("PASS: Joonestuse 3D lehtdetail (seinad, avad, serva tõmbamine, STEP ja lahtilaotus tagasi loetud).")
    End Sub
End Module
