Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports DxfSorter.Laser

' Laserile ettevalmistus (sünteetilised joonised, kliendi andmeid pole): raam + tiitlitekstid, detail mõõtkavas 1:2 (100 x 50 joonisel = 200 x 100 mm),
' kaks ava, külgvaade (paksus), lahti võetud mõõdud (joon + arv). Kontrollib mõõtkava leidmist, klappimatut mõõtu, mõõtudeta joonist,
' painutatud profiili, 1:1 DXF-i kirjutamist ja korduvat faili.
Friend Module LaserPrepRegression
    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Laseri ettevalmistus: " & message)
    End Sub

    Private Sub AddText(document As DxfDocument, value As String, x As Double, y As Double, Optional rotation As Double = 0)
        document.Entities.Add(New Text(value, New Vector2(x, y), 3.5) With {.Alignment = TextAlignment.MiddleCenter, .Rotation = rotation})
    End Sub

    Private Sub AddRectangle(document As DxfDocument, x As Double, y As Double, w As Double, h As Double)
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(x, y), New Polyline2DVertex(x + w, y), New Polyline2DVertex(x + w, y + h), New Polyline2DVertex(x, y + h)}, True))
    End Sub

    ' widthText: laiuse mõõdu arv (200 = õige 1:2 juures). withDims = False: mõõte pole. withProfile: lisatakse painutatud L-profiili vaade.
    Private Function Sample(path As String, widthText As String, withDims As Boolean, withProfile As Boolean) As String
        Dim document As New DxfDocument()
        AddRectangle(document, 0, 0, 420, 297)
        AddText(document, "MÕÕTKAVA 1:2", 330, 20)
        AddText(document, "Materjal S355MC", 330, 30)
        AddText(document, "Paksus 5", 330, 40)
        AddText(document, "Joonestas X", 330, 50)
        ' Detail 100 x 50 (joonisel), avad Ø10.
        AddRectangle(document, 50, 100, 100, 50)
        document.Entities.Add(New Circle(New Vector2(70, 125), 5))
        document.Entities.Add(New Circle(New Vector2(130, 125), 5))
        ' Külgvaade: 100 x 2,5 (5 mm paksus 1:2 juures).
        AddRectangle(document, 50, 170, 100, 2.5)
        If withDims Then
            document.Entities.Add(New Line(New Vector2(50, 90), New Vector2(150, 90)))
            AddText(document, widthText, 100, 92.5)
            document.Entities.Add(New Line(New Vector2(40, 100), New Vector2(40, 150)))
            AddText(document, "100", 37.5, 125, 90)
            document.Entities.Add(New Line(New Vector2(70, 160), New Vector2(130, 160)))
            AddText(document, "120", 100, 162.5)
        End If
        If withProfile Then
            ' L-profiil, paksus 2,5, siseraadius 2 (samakeskne kaarepaar): painutatud detaili vaade.
            Dim b = Math.Tan(Math.PI / 8)
            Dim ox = 200.0, oy = 100.0
            document.Entities.Add(New Polyline2D({New Polyline2DVertex(ox + 100, oy), New Polyline2DVertex(ox + 4.5, oy, -b), New Polyline2DVertex(ox, oy + 4.5),
                New Polyline2DVertex(ox, oy + 40), New Polyline2DVertex(ox + 2.5, oy + 40), New Polyline2DVertex(ox + 2.5, oy + 4.5, b),
                New Polyline2DVertex(ox + 4.5, oy + 2.5), New Polyline2DVertex(ox + 100, oy + 2.5)}, True))
            document.Entities.Add(New Line(New Vector2(ox + 4.5, oy - 10), New Vector2(ox + 100, oy - 10)))
            AddText(document, "191", ox + 52.25, oy - 7.5)
        End If
        document.Save(path)
        Return path
    End Function

    Public Sub Run()
        Dim root = Directory.CreateTempSubdirectory("lehemeister-laser-test-").FullName
        Try
            ' Õige mõõtkava: 1:2 mõõtudest, 200 x 100 mm, kaks ava, paksus tekstist, külgvaade kõrvale.
            Dim good = LaserPrep.Analyze(Sample(Path.Combine(root, "plaat.dxf"), "200", True, False))
            Expect(good.Parts.Count = 1, "üks detail (raam, tiitel ja külgvaade kõrvale), leiti " & good.Parts.Count)
            Dim part = good.Parts(0)
            Expect(Math.Abs(part.Factor - 2) < 0.000001 AndAlso part.ScaleText = "1:2", "mõõtkava 1:2 mõõtudest, leiti " & part.ScaleText)
            Expect(Math.Abs(part.Width - 200) < 0.001 AndAlso Math.Abs(part.Height - 100) < 0.001, "1:1 mõõdud 200 x 100, leiti " & part.Width & " x " & part.Height)
            Expect(part.HoleCount = 2 AndAlso part.AgreeingDimensions >= 2, "kaks ava ja vähemalt kaks klappivat mõõtu")
            Expect(part.Status = LaserStatus.Ok, "kontrollitud detail on OK: " & String.Join(" / ", part.Notes))
            Expect(part.Thickness.HasValue AndAlso Math.Abs(part.Thickness.Value - 5) < 0.001 AndAlso part.Material = "S355MC", "paksus 5 ja materjal tekstist")
            Expect(good.Ignored.ContainsKey("külgvaade"), "külgvaade jäetakse kõrvale")

            ' Klappimatu mõõt (250 joonisel 200 asemel): mõõtkava ikka 1:2, aga detail kontrolli.
            Dim wrong = LaserPrep.Analyze(Sample(Path.Combine(root, "vale.dxf"), "250", True, False))
            Expect(wrong.Parts.Count = 1 AndAlso wrong.Parts(0).Status = LaserStatus.Check AndAlso wrong.Parts(0).Notes.Any(Function(n) n.Contains("ei klapi")), "klappimatu mõõt → Kontrolli")

            ' Mõõtudeta: mõõtkava eeldatud 1:1 ja kontrolli.
            Dim bare = LaserPrep.Analyze(Sample(Path.Combine(root, "mõõtudeta.dxf"), "", False, False))
            Expect(bare.Parts.Count >= 1 AndAlso bare.Parts.All(Function(p) p.Status <> LaserStatus.Ok), "mõõtudeta joonis ei ole kunagi OK")

            ' Painutatud profiil joonisel: detail kontrolli.
            Dim bent = LaserPrep.Analyze(Sample(Path.Combine(root, "painutatud.dxf"), "200", True, True))
            Expect(bent.Ignored.ContainsKey("painutatud profiili vaade") AndAlso bent.Parts.All(Function(p) p.Status = LaserStatus.Check), "painutatud profiil → vaade kõrvale, detail Kontrolli")

            ' Kaar (poolring väljapoole, 1:1): suund peab jääma õigeks – kõrgus 50 + 10.
            Dim tab As New DxfDocument()
            tab.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0), New Polyline2DVertex(100, 0), New Polyline2DVertex(100, 50), New Polyline2DVertex(60, 50, 1),
                New Polyline2DVertex(40, 50), New Polyline2DVertex(0, 50)}, True))
            tab.Entities.Add(New Line(New Vector2(0, -10), New Vector2(100, -10)))
            AddText(tab, "100", 50, -7.5)
            tab.Entities.Add(New Line(New Vector2(-10, 0), New Vector2(-10, 60)))
            AddText(tab, "60", -12.5, 30, 90)
            tab.Save(Path.Combine(root, "sakk.dxf"))
            Dim tabResult = LaserPrep.Analyze(Path.Combine(root, "sakk.dxf"))
            Expect(tabResult.Parts.Count = 1 AndAlso Math.Abs(tabResult.Parts(0).Height - 60) < 0.001 AndAlso tabResult.Parts(0).Status = LaserStatus.Ok, "kaare suund: sakk 100 x 60, OK")
            Dim tabFile = LaserPrep.Write(tabResult.Parts(0), Path.Combine(root, "sakk"))
            Dim tabRead = DxfDocument.Load(tabFile).Entities.Polylines2D.Single()
            Expect(tabRead.Vertexes.Any(Function(v) Math.Abs(Math.Abs(v.Bulge) - 1) < 0.000001), "kaar kirjutatakse kaarena (bulge 1)")

            FlatPatternSheet(root)
            PartsTableSheet(root)
            SolidWorksSheet(root)

            ' Partii: OK detail sihtkausta 1:1, kahtlane alamkausta, sama fail üks kord, aruanne.
            Dim input = Directory.CreateDirectory(Path.Combine(root, "sisend")).FullName
            File.Copy(Path.Combine(root, "plaat.dxf"), Path.Combine(input, "A.dxf"))
            File.Copy(Path.Combine(root, "plaat.dxf"), Path.Combine(input, "B.dxf"))
            File.Copy(Path.Combine(root, "vale.dxf"), Path.Combine(input, "C.dxf"))
            Dim output = Path.Combine(root, "valjund")
            Dim results = LaserPrep.Process(Directory.GetFiles(input).OrderBy(Function(f) f), output)
            Expect(results.Count = 3 AndAlso results(1).DuplicateOf <> "" AndAlso results(1).Parts.Count = 0, "baidiliselt sama fail töödeldakse üks kord")
            Dim written = results(0).Parts(0).OutputPath
            Expect(File.Exists(written) AndAlso Path.GetDirectoryName(written) = output, "OK detail sihtkausta juurde")
            Expect(Path.GetDirectoryName(results(2).Parts(0).OutputPath) = Path.Combine(output, LaserPrep.CheckFolder), "kahtlane detail kausta Kontrolli")
            Dim reread = DxfDocument.Load(written)
            Dim points = reread.Entities.Polylines2D.SelectMany(Function(p) p.Vertexes.Select(Function(v) v.Position)).ToList()
            Expect(Math.Abs(points.Max(Function(p) p.X) - points.Min(Function(p) p.X) - 200) < 0.001 AndAlso Math.Abs(points.Max(Function(p) p.Y) - points.Min(Function(p) p.Y) - 100) < 0.001, "kirjutatud DXF on 1:1 (200 x 100 mm)")
            Expect(reread.Entities.Circles.Count() = 2 AndAlso reread.Entities.Circles.All(Function(c) Math.Abs(c.Radius - 10) < 0.001), "avad Ø20 mm (Ø10 joonisel 1:2)")
            Expect(Path.GetFileName(written) = "A_5mm_200x100.dxf", "failinimi nimi_paksus_LxK: " & Path.GetFileName(written))
            Expect(File.Exists(Path.Combine(output, LaserPrep.ReportName)), "aruanne kirjutatud")
            Console.WriteLine("PASS: laseri ettevalmistus — mõõtkava 1:2 lahti võetud mõõtudest, 1:1 DXF (200 x 100, avad Ø20), raam/tiitel/külgvaade kõrvale, paksus ja materjal tekstist, klappimatu mõõt ja mõõtudeta joonis → Kontrolli, painutatud profiil, kaare suund, painutatud detaili joonis (ainult lahtilaotus, ka Painutuses), tükitabeli positsioonid (pos 1, pos 2, detailvaated kõrvale), korduv fail üks kord, aruanne.")
        Finally
            Directory.Delete(root, True)
        End Try
    End Sub
    ' 1.13.35: SolidWorksi joonis ühel kihil. Plaat 120 x 60 kolme avaga, avadel Ø-mõõdud ja teljeristi plokk (SW_CENTERMARKSYMBOL),
    ' mille kriipsud ulatuvad plaadi servani; kõrval külgvaade 12 x 60, ümber raam tekstidega. Detail on plaat koos avadega – mitte avad
    ' eraldi detailidena ja mitte "raam" (varem: mõõdetud avad tegid plaadist raami ja teljeristid lõhkusid kontuuri).
    Private Sub SolidWorksSheet(root As String)
        Dim document As New DxfDocument()
        Dim box = Sub(x As Double, y As Double, w As Double, h As Double)
                      document.Entities.Add(New Line(New Vector2(x, y), New Vector2(x + w, y)))
                      document.Entities.Add(New Line(New Vector2(x + w, y), New Vector2(x + w, y + h)))
                      document.Entities.Add(New Line(New Vector2(x + w, y + h), New Vector2(x, y + h)))
                      document.Entities.Add(New Line(New Vector2(x, y + h), New Vector2(x, y)))
                  End Sub
        box(0, 0, 210, 148.5)
        AddText(document, "Drawing", 150, 10) : AddText(document, "ISO 2768-mK", 180, 10) : AddText(document, "A5", 200, 5)
        box(25, 60, 120, 60)
        box(179, 60, 12, 60)
        Dim mark As New netDxf.Blocks.Block("SW_CENTERMARKSYMBOL_0", New EntityObject() {
            New Line(New Vector2(-7, 0), New Vector2(7, 0)), New Line(New Vector2(0, -7), New Vector2(0, 7))})
        For Each hole In {(X:=32.0, Y:=70.0, R:=4.5), (X:=32.0, Y:=110.0, R:=4.5), (X:=85.0, Y:=90.0, R:=17.5)}
            Dim circle As New Circle(New Vector2(hole.X, hole.Y), hole.R)
            document.Entities.Add(circle)
            document.Entities.Add(New DiametricDimension(circle, 45))
            document.Entities.Add(New Insert(mark, New Vector2(hole.X, hole.Y)))
        Next
        Dim file = Path.Combine(root, "solidworks.dxf")
        document.Save(file)
        Dim drawing = LaserPrep.Analyze(file)
        Expect(drawing.Parts.Count = 1, "SolidWorksi joonis: üks detail, saadi " & drawing.Parts.Count.ToString() & " (" & String.Join(", ", drawing.Parts.Select(Function(p) p.Width.ToString("0") & "x" & p.Height.ToString("0"))) & ")")
        Dim part = drawing.Parts(0)
        Expect(Math.Abs(part.Width - 120) < 0.01 AndAlso Math.Abs(part.Height - 60) < 0.01 AndAlso part.HoleCount = 3, "SolidWorksi joonis: plaat 120 x 60 kolme avaga, saadi " & part.Width.ToString("0.##") & " x " & part.Height.ToString("0.##") & ", avasid " & part.HoleCount.ToString())
        Expect(drawing.Notes.Any(Function(n) n.Contains("sümbol")), "SolidWorksi sümboliplokid on märkustes kokku loetud")
        Expect(drawing.Ignored.ContainsKey("külgvaade"), "SolidWorksi joonis: külgvaade kõrvale")
    End Sub

    ' Painutatud detaili joonis: lahtilaotus 1:2 (100 x 50 joonisel = 200 x 100 mm) paindejoonega (kriipsjoon, kiht "Bend Centerline")
    ' ja märkega "UP 90° R9", kõrval sama detaili külgvaade (L-profiil) ja pealtvaade 1:1, tükitabelis "PL-6 200x100 | S235JR".
    ' Laserile tuleb ainult lahtilaotus (1:2, paksus 6), Painutus loeb sama vaate ja painde.
    Private Sub FlatPatternSheet(root As String)
        Dim document As New DxfDocument()
        Dim bendLayer As New netDxf.Tables.Layer("Bend Centerline (ISO)")
        document.Layers.Add(bendLayer)
        AddRectangle(document, 50, 100, 100, 50)
        document.Entities.Add(New Circle(New Vector2(60, 110), 2.5))
        document.Entities.Add(New Line(New Vector2(50, 135), New Vector2(150, 135)) With {.Layer = bendLayer, .Linetype = netDxf.Tables.Linetype.Dashed})
        AddText(document, "UP 90° R9", 100, 138)
        document.Entities.Add(New Line(New Vector2(50, 90), New Vector2(150, 90)))
        AddText(document, "200", 100, 92.5)
        document.Entities.Add(New Line(New Vector2(40, 100), New Vector2(40, 150)))
        AddText(document, "100", 37.5, 125, 90)
        ' Pealtvaade 1:1 (painutatud detail ülevalt: 200 x 70) ja külgvaade (L 70 / 30, paksus 6) – mõõtudega, aga mitte lahtilaotus.
        AddRectangle(document, 200, 100, 200, 70)
        document.Entities.Add(New Line(New Vector2(200, 90), New Vector2(400, 90)))
        AddText(document, "200", 300, 92.5)
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(450, 100), New Polyline2DVertex(520, 100), New Polyline2DVertex(520, 106), New Polyline2DVertex(456, 106),
            New Polyline2DVertex(456, 130), New Polyline2DVertex(450, 130)}, True))
        document.Entities.Add(New Line(New Vector2(450, 90), New Vector2(520, 90)))
        AddText(document, "70", 485, 92.5)
        AddText(document, "PL-6 200x100", 300, 20)
        AddText(document, "S235JR", 360, 20)
        Dim sample = Path.Combine(root, "painutatud-leht.dxf")
        document.Save(sample)

        Dim result = LaserPrep.Analyze(sample)
        Expect(result.Parts.Count = 1, "painutatud detaili joonis: ainult lahtilaotus, leiti " & result.Parts.Count)
        Dim flat = result.Parts(0)
        Expect(flat.IsFlatPattern AndAlso flat.SourceBends.Count = 1 AndAlso flat.SourceBends(0).Up AndAlso Math.Abs(flat.SourceBends(0).Radius - 9) < 0.001, "lahtilaotus ja paine UP 90° R9")
        Expect(Math.Abs(flat.Factor - 2) < 0.000001 AndAlso Math.Abs(flat.Width - 200) < 0.001 AndAlso Math.Abs(flat.Height - 100) < 0.001, "lahtilaotus 1:2 → 200 x 100 mm")
        Expect(flat.Thickness.HasValue AndAlso Math.Abs(flat.Thickness.Value - 6) < 0.001 AndAlso flat.Material = "S235JR", "paksus 6 ja materjal tükitabelist")
        Expect(flat.Status = LaserStatus.Ok, "lahtilaotus on OK: " & String.Join(" / ", flat.Notes))
        Expect(result.Ignored.ContainsKey("vaade (joonisel on lahtilaotus)"), "teised vaated kõrvale")
        Dim bend = flat.SourceBends(0)
        Expect(Math.Abs((bend.Y1 - flat.SourceBounds.MinY) * flat.Factor - 70) < 0.001 AndAlso Math.Abs(Math.Abs(bend.X2 - bend.X1) * flat.Factor - 200) < 0.001, "paindejoon 70 mm alt, üle kogu laiuse")

        Dim sheet = DxfSorter.Bending.DrawingSheetBends.Read(sample)
        Expect(sheet.Blank IsNot Nothing AndAlso Math.Abs(sheet.Scale - 2) < 0.000001 AndAlso sheet.Marks.Count = 1, "Painutus: sama vaade mõõtkavas 1:2 ja üks paine – " & String.Join(" / ", sheet.Notes))
        Expect(sheet.Marks(0).Up AndAlso Math.Abs(sheet.Marks(0).Length - 200) < 0.01, "Painutus: paine UP, pikkus 200 mm")
    End Sub

    ' Mitme detailiga joonis tükitabeliga (Inventori PARTS LIST): pos 1 PL-8 200x100 (1:1), pos 2 PL-5 60x40 suurendatult 2:1 paindejoonega,
    ' mille märge "DOWN 90° R6" on eemal ja viitejoonega; lisaks külgvaade, detailvaate ring (kiht Detail Boundary) üle pos 1 serva
    ' ja detailvaade 2:1, mida tabelis pole. Laserile tuleb täpselt pos 1 ja pos 2 tabeli paksuse, materjali ja kogusega.
    Private Sub PartsTableSheet(root As String)
        Dim document As New DxfDocument()
        Dim bendLayer As New netDxf.Tables.Layer("Bend Centerline (ISO)")
        Dim detailLayer As New netDxf.Tables.Layer("Detail Boundary (ISO)")
        document.Layers.Add(bendLayer)
        document.Layers.Add(detailLayer)
        ' Pos 1: 200 x 100, ava Ø20.
        AddRectangle(document, 0, 0, 200, 100)
        document.Entities.Add(New Circle(New Vector2(40, 50), 10))
        document.Entities.Add(New Line(New Vector2(0, -10), New Vector2(200, -10)))
        AddText(document, "200", 100, -7.5)
        document.Entities.Add(New Line(New Vector2(-10, 0), New Vector2(-10, 100)))
        AddText(document, "100", -12.5, 50, 90)
        ' Detailvaate ring üle serva (ei ole lõikejoon) ja selle täht.
        document.Entities.Add(New Circle(New Vector2(200, 50), 15) With {.Layer = detailLayer})
        AddText(document, "A", 222, 70)
        ' Külgvaade (paksus 8).
        AddRectangle(document, 0, 150, 200, 8)
        ' Pos 2: 60 x 40 joonisel 2:1 (120 x 80), paindejoon keskel, märge eemal viitejoonega.
        AddRectangle(document, 300, 0, 120, 80)
        document.Entities.Add(New Line(New Vector2(360, 0), New Vector2(360, 80)) With {.Layer = bendLayer, .Linetype = netDxf.Tables.Linetype.Dashed})
        document.Entities.Add(New Line(New Vector2(300, -10), New Vector2(420, -10)))
        AddText(document, "60", 360, -7.5)
        document.Entities.Add(New Line(New Vector2(430, 0), New Vector2(430, 80)))
        AddText(document, "40", 432.5, 40, 90)
        AddText(document, "DOWN 90° R6", 280, 130)
        document.Entities.Add(New Leader({New Vector2(280, 125), New Vector2(360, 40)}))
        ' Detailvaade 2:1 (sõlm 20 x 10), mida tükitabelis pole.
        AddRectangle(document, 500, 0, 40, 20)
        document.Entities.Add(New Line(New Vector2(500, -10), New Vector2(540, -10)))
        AddText(document, "20", 520, -7.5)
        AddText(document, "A ( 1 : 1 )", 520, 30)
        ' Tükitabel: pos | kogus | nimetus | materjal | mass.
        For Each row In {({"1", "1", "PL-8 200x100", "S355J2", "1,3"}, -60.0), ({"2", "4", "PL-5 60x40", "S235JR", "0,1"}, -70.0)}
            Dim x = 300.0
            For Each cell In row.Item1
                AddText(document, cell, x, row.Item2)
                x += If(cell.StartsWith("PL", StringComparison.Ordinal), 70, 25)
            Next
        Next
        Dim sample = Path.Combine(root, "tukitabel.dxf")
        document.Save(sample)

        Dim result = LaserPrep.Analyze(sample)
        Expect(result.Parts.Count = 2, "tükitabel: 2 detaili, leiti " & result.Parts.Count & " (" & String.Join(", ", result.Parts.Select(Function(p) p.Name)) & ")")
        Dim first = result.Parts(0), second = result.Parts(1)
        Expect(first.Name = "tukitabel_pos1" AndAlso second.Name = "tukitabel_pos2", "nimed pos järgi: " & first.Name & ", " & second.Name)
        Expect(Math.Abs(first.Width - 200) < 0.001 AndAlso Math.Abs(first.Height - 100) < 0.001 AndAlso first.Thickness.GetValueOrDefault() = 8 AndAlso first.Material = "S355J2" AndAlso first.Quantity.GetValueOrDefault() = 1, "pos 1: 200 x 100, PL-8 S355J2, 1 tk")
        Expect(Math.Abs(second.Factor - 0.5) < 0.000001 AndAlso Math.Abs(second.Width - 60) < 0.001 AndAlso second.Thickness.GetValueOrDefault() = 5 AndAlso second.Material = "S235JR" AndAlso second.Quantity.GetValueOrDefault() = 4, "pos 2: suurendus 2:1 → 60 x 40, PL-5 S235JR, 4 tk")
        Expect(second.IsFlatPattern AndAlso second.SourceBends.Count = 1 AndAlso Not second.SourceBends(0).Up AndAlso Math.Abs(second.SourceBends(0).Radius - 6) < 0.001, "pos 2: paine viitejoonega märkest (DOWN 90° R6)")
        Expect(first.Status = LaserStatus.Ok AndAlso second.Status = LaserStatus.Ok, "mõlemad OK (detailvaate ring ei ristu): " & String.Join(" / ", first.Notes.Concat(second.Notes)))
        Expect(result.Ignored.ContainsKey("vaade (tükitabelis pole)"), "detailvaade kõrvale")
    End Sub
End Module
