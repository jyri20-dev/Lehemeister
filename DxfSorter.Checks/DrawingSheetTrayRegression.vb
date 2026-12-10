Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.StepImport
Imports netDxf
Imports netDxf.Blocks
Imports netDxf.Entities
Imports netDxf.Tables

''' <summary>Kandik joonislehelt (sünteetiline): pidevjoonega paindejooned, mis on V-nurgasälkudega kolmeks tükeldatud (igal tükil oma
''' märge), ja avade keskmärgid (SW_CENTERMARKSYMBOL plokk, telgjoon) märkmete kõrval. Keskmärgi rist ei tohi saada paindejooneks,
''' tükid ei tohi venida üle sälgu ega korduda. Ristuvad painded: tahkis ainult aruandega, lahtilaotuse nurgad taastatakse.</summary>
Friend Module DrawingSheetTrayRegression
    Private Const Width As Double = 400
    Private Const Height As Double = 250
    Private Const Flange As Double = 25
    Private Const TipPast As Double = 0.7

    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "DrawingSheetTray-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim source = Path.Combine(folder, "kandik.dxf")
            WriteSheet(source)
            Dim sheet = DrawingSheetBends.Read(source)
            If sheet.Blank Is Nothing Then Throw New Exception("Kandiku laotus peab leiduma: " & String.Join(" | ", sheet.Notes))
            If sheet.Marks.Count <> 8 Then Throw New Exception("Kandikul on 8 painet (3 + 3 tükki ja 2 risti), leiti " & sheet.Marks.Count.ToString() & ": " & String.Join(" | ", sheet.Notes))
            Dim horizontal = sheet.Marks.Where(Function(m) Math.Abs(m.Y1 - m.Y2) < 0.01).ToList()
            Dim vertical = sheet.Marks.Where(Function(m) Math.Abs(m.X1 - m.X2) < 0.01).ToList()
            If horizontal.Count <> 6 OrElse vertical.Count <> 2 Then Throw New Exception("Pikisuunas 6 ja ristisuunas 2 painet.")
            For Each y In {Flange, Height - Flange}
                Dim onLine = horizontal.Where(Function(m) Math.Abs(m.Y1 - y) < 0.01).OrderBy(Function(m) Math.Min(m.X1, m.X2)).ToList()
                If onLine.Count <> 3 Then Throw New Exception("Sälkudega tükeldatud paindejoonel peab olema 3 painet (y=" & y.ToString() & ").")
                Dim spans = onLine.Select(Function(m) (Lo:=Math.Min(m.X1, m.X2), Hi:=Math.Max(m.X1, m.X2))).ToList()
                If Math.Abs(spans(0).Lo) > 0.01 OrElse Math.Abs(spans(2).Hi - Width) > 0.01 Then Throw New Exception("Äärmised tükid algavad ja lõpevad kontuuril.")
                If spans(0).Hi > 100 OrElse spans(1).Lo < 100 OrElse spans(1).Hi > 300 OrElse spans(2).Lo < 300 Then Throw New Exception("Tükk ei tohi venida üle sälgu.")
            Next
            If sheet.Marks.Any(Function(m) Math.Abs(m.Y1 - 45) < 1 OrElse Math.Abs(m.Y1 - 205) < 1) Then Throw New Exception("Ava keskmärgi rist ei ole paindejoon.")
            For Each m In vertical
                If Math.Abs(Math.Min(m.Y1, m.Y2) - (Flange + TipPast)) > 0.01 OrElse Math.Abs(Math.Max(m.Y1, m.Y2) - (Height - Flange - TipPast)) > 0.01 Then
                    Throw New Exception("Ristisuunaline paine ulatub sälgu tipust tipuni.")
                End If
            Next
            If sheet.Blank.Cutouts.Count <> 1 Then Throw New Exception("Põhja aken peab olema laotuse väljalõige, leiti " & sheet.Blank.Cutouts.Count.ToString() & ".")
            Dim cutFile = sheet.Blank.WriteCutDxf(Path.Combine(folder, "loige"), "kandik")
            If FlatBlank.Load(cutFile).Cutouts.Count <> 1 Then Throw New Exception("Lõike-DXF-is peab aken olema.")
            Console.WriteLine("PASS: kandik joonislehelt: 8 pidevjoonega painet sälkudega tükkidena, avade keskmärgid ei ole painded, aken lõike-DXF-is.")

            ' Joonisleht mõõtkavas 1:5 (A3 raam 2100 × 1485 ühikut, sees vaated): ei ole lahtilaotus, muidu läheks programm külgvaatesse.
            Dim framed = Path.Combine(folder, "raam.dxf")
            Dim frameDoc As New DxfDocument(Header.DxfVersion.AutoCad2010)
            Dim frame = {New Vector2(0, 0), New Vector2(2000, 0), New Vector2(2000, 1400), New Vector2(0, 1400)}
            For i = 0 To 3
                frameDoc.Entities.Add(New Line(frame(i), frame((i + 1) Mod 4)))
            Next
            For k = 0 To 5
                Dim x0 = 100 + k * 300.0
                Dim box = {New Vector2(x0, 100), New Vector2(x0 + 200, 100), New Vector2(x0 + 200, 300), New Vector2(x0, 300)}
                For i = 0 To 3
                    frameDoc.Entities.Add(New Line(box(i), box((i + 1) Mod 4)))
                Next
            Next
            frameDoc.Save(framed)
            Try
                FlatBlank.Load(framed)
                Throw New Exception("Mõõtkavas 1:5 joonislehe raam ei ole lahtilaotus.")
            Catch ex As InvalidDataException
                If Not ex.Message.Contains("joonisleht") Then Throw New Exception("Põhjus peab olema joonisleht: " & ex.Message)
            End Try
            Dim plate = Path.Combine(folder, "plaat.dxf")
            Dim plateDoc As New DxfDocument(Header.DxfVersion.AutoCad2010)
            For i = 0 To 3
                plateDoc.Entities.Add(New Line(frame(i), frame((i + 1) Mod 4)))
            Next
            plateDoc.Entities.Add(New Circle(New Vector2(1000, 700), 20))
            plateDoc.Save(plate)
            If FlatBlank.Load(plate) Is Nothing Then Throw New Exception("Suur ristkülikplaat ilma joonise sisuta on lahtilaotus.")
            Console.WriteLine("PASS: joonislehe raam mõõtkavas 1:5 ei ole lahtilaotus, sama suur plaat on.")

            ' Tahkis: ristuvad painded kohtuvad sälgus. Ilma aruandeta selge keeld, aruandega nurk välja ja lahtilaotuses tagasi.
            Dim thickness = 3.0
            Dim strictFile = Path.Combine(folder, "range.step")
            Try
                BentSolidStep.Write(strictFile, "kandik", sheet.Blank.Contour, sheet.Blank.Holes, sheet.Marks, thickness, cutouts:=sheet.Blank.Cutouts)
                Throw New Exception("Ristuvate painetega kandik vajab aruannet (SimplifyCorners).")
            Catch ex As InvalidDataException
                If Not ex.Message.Contains("nurgasälgus") Then Throw New Exception("Keelu põhjus peab nimetama nurgasälku: " & ex.Message)
            End Try
            Dim report As New BentSolidReport With {.SimplifyCorners = True}
            Dim stepFile = Path.Combine(folder, "kandik.step")
            Dim faces = BentSolidStep.Write(stepFile, "kandik", sheet.Blank.Contour, sheet.Blank.Holes, sheet.Marks, thickness, report, sheet.Blank.Cutouts)
            If faces <= 0 OrElse report.CornerCuts.Count <> 4 Then Throw New Exception("Kandiku tahkis 4 lihtsustatud nurgaga, saadi " & report.CornerCuts.Count.ToString() & ".")
            Dim data = BystronicData.LoadEmbedded()
            Dim setup As New BendSetup With {.Material = data.Materials.First(Function(m) m.Name.Contains("S355")), .Thickness = thickness, .Machine = PressBrakeMachine.Xpert320Name}
            Dim choice = BendAdvisor.RadiusChoices(data, setup.Material, thickness, 4, data.Dies.First(), data.Punches.First(), setup.Machine, False, 90, True).First()
            setup.Die = choice.Die : setup.Punch = choice.Punch
            ' Sama tee mis programmis: mudel kannab aruannet, töökoja lahtilaotus taastab sälgu tipud ise.
            Dim model = SheetMetalModel.Load(stepFile)
            model.Corners = report
            Dim shop = StepBending.ShopPattern(model, setup)
            If shop.Pattern Is Nothing OrElse shop.CornersMissing Then Throw New Exception("Töökoja lahtilaotus peab tekkima ja nurgad taastuma: " & String.Join(" | ", shop.Problems))
            Dim shopFile = StepFlatExport.Export(shop.Pattern, Path.Combine(folder, "too"), "kandik", False)
            If FlatBlank.Load(shopFile).Cutouts.Count <> 1 Then Throw New Exception("Töökoja lahtilaotuses peab aken olema (STEP-i kaudu).")
            ' 3D-vaade sama osade jaotusega (mitte lihtsustatud voltimine): kandiku seinad on ääre kõrgusel, aken jääb sisse.
            Dim mesh = BentModelBuilder.Build(sheet.Blank.Contour, sheet.Blank.Holes, sheet.Marks, thickness, sheet.Blank.Cutouts)
            If mesh.Notes.Any(Function(n) n IsNot Nothing AndAlso n.StartsWith("3D-vaade lihtsustatud")) Then Throw New Exception("3D-vaade peab tulema osade jaotusest: " & String.Join(" | ", mesh.Notes))
            Dim heights = mesh.Vertices.Select(Function(v) v(2)).ToList()
            If heights.Max() - heights.Min() < 90 OrElse heights.Max() - heights.Min() > 110 Then
                Throw New Exception("Kandiku seinad on 100 mm kõrged (ristpainded), 3D kõrgus " & (heights.Max() - heights.Min()).ToString("0.#") & " mm.")
            End If
            Dim outer = shop.Pattern.Contours.OrderByDescending(Function(c) Math.Abs(c.SignedArea())).First()
            If outer.Vertices.Count <> sheet.Blank.Contour.Count Then
                Throw New Exception("Taastatud lahtilaotusel sama arv kontuuri lõike kui joonisel: " & outer.Vertices.Count.ToString() & " / " & sheet.Blank.Contour.Count.ToString())
            End If
            Console.WriteLine("PASS: ristuvate painetega kandik: ilma aruandeta keeld, aruandega tahkis ja lahtilaotuse V-sälgud joonise järgi.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    ''' <summary>Laotus 400 × 250 (1:1): ääred 25, ristpainded x = 100 ja 300, V-sälgu tipp 0,7 mm üle paindejoone (nagu SolidWorksi kandikul).</summary>
    Private Sub WriteSheet(fileName As String)
        Dim doc As New DxfDocument(Header.DxfVersion.AutoCad2010)
        Dim d = Flange + TipPast
        Dim outline As New List(Of Vector2) From {
            New Vector2(0, 0), New Vector2(100 - d, 0), New Vector2(100, d), New Vector2(100 + d, 0),
            New Vector2(300 - d, 0), New Vector2(300, d), New Vector2(300 + d, 0), New Vector2(Width, 0),
            New Vector2(Width, Height), New Vector2(300 + d, Height), New Vector2(300, Height - d), New Vector2(300 - d, Height),
            New Vector2(100 + d, Height), New Vector2(100, Height - d), New Vector2(100 - d, Height), New Vector2(0, Height)}
        For i = 0 To outline.Count - 1
            Dim a = outline(i), b = outline((i + 1) Mod outline.Count)
            doc.Entities.Add(New Line(a, b))
        Next
        ' Pidevjoonega paindejooned; pikisuunalised lõpevad sälgu külgedel (sälk on paindejoonel 1,4 mm lai).
        For Each y In {Flange, Height - Flange}
            For Each span In {(0.0, 100 - TipPast), (100 + TipPast, 300 - TipPast), (300 + TipPast, Width)}
                doc.Entities.Add(New Line(New Vector2(span.Item1, y), New Vector2(span.Item2, y)))
            Next
        Next
        For Each x In {100.0, 300.0}
            doc.Entities.Add(New Line(New Vector2(x, Flange + TipPast), New Vector2(x, Height - Flange - TipPast)))
        Next
        ' Aken põhjas (muukujuline väljalõige, mitte ring).
        Dim window = {New Vector2(150, 80), New Vector2(250, 80), New Vector2(250, 170), New Vector2(150, 170)}
        For i = 0 To 3
            doc.Entities.Add(New Line(window(i), window((i + 1) Mod 4)))
        Next
        ' Märkmed nagu SolidWorksi joonisel: pikisuunalised tüki keskel, ristisuunalised 20 mm vasakul ja 90° pööratud.
        For Each y In {Flange + 20, Height - Flange - 6}
            For Each x In {40.0, 180.0, 330.0}
                doc.Entities.Add(New MText("UP  90%%d  R 4", New Vector3(x, y, 0), 5))
            Next
        Next
        For Each x In {100.0, 300.0}
            doc.Entities.Add(New MText("UP  90%%d  R 4", New Vector3(x - 20, 120, 0), 5) With {.Rotation = 90})
        Next
        ' Avad ja nende keskmärgid (telgjoone rist plokis) samal kõrgusel kui märkmed.
        Dim centerLine = Linetype.Center
        Dim mark As New Block("SW_CENTERMARKSYMBOL_1")
        For Each arm In {(-6.0, 0.0, -2.0, 0.0), (2.0, 0.0, 6.0, 0.0), (0.0, -6.0, 0.0, -2.0), (0.0, 2.0, 0.0, 6.0)}
            mark.Entities.Add(New Line(New Vector2(arm.Item1, arm.Item2), New Vector2(arm.Item3, arm.Item4)) With {.Linetype = centerLine})
        Next
        For Each center In {New Vector2(150, Flange + 20), New Vector2(250, Flange + 20), New Vector2(150, Height - Flange - 20), New Vector2(250, Height - Flange - 20)}
            doc.Entities.Add(New Circle(center, 3.5))
            doc.Entities.Add(New Insert(mark, center))
        Next
        doc.Save(fileName)
    End Sub
End Module
