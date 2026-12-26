Imports System.IO
Imports DxfSorter
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

''' <summary>1.43.0: toru kirjeldus, STEP-tahkis, pilt ja laotus. Tahkise kuju on eraldi kontrollitud teise CAD-tuumaga (1300 juhuslikku toru,
''' maht erines kuni 0,02 %); siin hoitakse kinni, et kest on suletud, maht õige ja fail avaneb samasuguse toruna.</summary>
Friend Module TubeRegression
    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Toru: " & message)
    End Sub

    Private Function MeshVolume(part As TubePart, ByRef outside As Double) As Double
        Dim total = 0.0
        outside = 0
        For Each patch In New TubeMesh(part).Patches
            For k = 0 To patch.Triangles.Count - 3 Step 3
                Dim a = patch.Points(patch.Triangles(k)), b = patch.Points(patch.Triangles(k + 1)), c = patch.Points(patch.Triangles(k + 2)), n = patch.Normals(patch.Triangles(k)), m = patch.Normals(patch.Triangles(k + 1))
                Dim u = {b(0) - a(0), b(1) - a(1), b(2) - a(2)}, v = {c(0) - a(0), c(1) - a(1), c(2) - a(2)}
                Dim x = {u(1) * v(2) - u(2) * v(1), u(2) * v(0) - u(0) * v(2), u(0) * v(1) - u(1) * v(0)}
                total += Math.Sign(x(0) * (n(0) + m(0)) + x(1) * (n(1) + m(1)) + x(2) * (n(2) + m(2))) * (a(0) * x(0) + a(1) * x(1) + a(2) * x(2)) / 6
                If patch.Face = TubeFace.Outside Then outside += Math.Sqrt(x(0) * x(0) + x(1) * x(1) + x(2) * x(2)) / 2
            Next
        Next
        Return total
    End Function

    Private Function Area(points As List(Of (X As Double, Y As Double))) As Double
        Return Math.Abs(Enumerable.Range(0, points.Count).Sum(Function(k) points(k).X * points((k + 1) Mod points.Count).Y - points((k + 1) Mod points.Count).X * points(k).Y)) / 2
    End Function

    Private Sub CheckTube(part As TubePart, folder As String, name As String)
        Expect(part.Problem() = "", name & ": " & part.Problem())
        Expect(TubePart.FromText(part.ToText()).ToText() = part.ToText(), name & ": tekst ei tule tagasi")
        Dim target = Path.Combine(folder, "toru.step")
        Dim item As New TubeItem(part, {10.0, -20.0, 30.0}, {1.0, 1.0, 0.2})
        TubeSolid.WriteAll({item}, target)
        Dim back = TubeSolid.Read(target)
        Expect(back IsNot Nothing AndAlso back.Count = 1 AndAlso back(0).Part.ToText() = part.ToText(), name & ": STEP ei avane sama toruna")
        Dim volume = New TubeSection(part).Volume(), outside = 0.0, seen = MeshVolume(part, outside)
        Expect(Math.Abs(seen - volume) < 0.013 * volume, name & ": pildi maht " & seen & ", arvutatud " & volume)
        Dim spread As New TubeSpread(part)
        Dim flat = Area(spread.Outline) - spread.Cutouts.Sum(Function(cut) Area(cut)) - spread.Circles.Sum(Function(ring) Math.PI * ring.Radius * ring.Radius)
        Expect(Math.Abs(flat - outside) < 0.003 * outside, name & ": laotuse pindala " & flat & ", pildil " & outside)
        Expect(spread.Cutouts.All(Function(cut) cut.All(Function(p) p.Y > 0 AndAlso p.Y < spread.Around)), name & ": õmblus läheb läbi ava")
        spread.ToDxf().Save(Path.Combine(folder, "toru.dxf"))
        ' Muudetud kujuga fail ei tohi avaneda vana kirjelduse järgi.
        Dim text = File.ReadAllText(target), at = text.LastIndexOf("CARTESIAN_POINT", StringComparison.Ordinal)
        File.WriteAllText(target, text.Remove(at, 9).Insert(at, "CARTESIAX"))
        Expect(TubeSolid.Read(target) Is Nothing, name & ": muudetud fail avanes endise toruna")
    End Sub

    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "lehemeister-toru-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            ' Teadaolevad mahud.
            Dim round = TubePart.Round(60, 3, 200)
            Expect(Math.Abs(New TubeSection(round).Volume() - Math.PI * (900 - 729) * 200) < 1, "ümartoru maht")
            round.StartCut = New TubeEnd With {.Kind = TubeEndKind.Miter, .Angle = 45, .Turn = 90}
            Expect(Math.Abs(New TubeSection(round).Volume() - Math.PI * (900 - 729) * 170) < 1, "kaldlõike maht")
            round.Holes.Add(New TubeHole With {.Kind = TubeHoleKind.Round, .X = 120, .Turn = 90, .Length = 20, .Through = True})
            CheckTube(round, folder, "ümartoru kaldlõike ja läbiva avaga")
            Dim box = TubePart.Box(60, 40, 3, 300)
            Expect(box.Corner = 6 AndAlso Math.Abs(New TubeSection(box).WallArea() - ((60 * 40 - (4 - Math.PI) * 36) - (54 * 34 - (4 - Math.PI) * 9))) < 0.01, "nelikanttoru ristlõige")
            box.Holes.Add(New TubeHole With {.Kind = TubeHoleKind.Slot, .X = 80, .Turn = 90, .Length = 40, .Width = 12, .Offset = 5})
            ' Ava täpselt külje tasase osa laiune (48 mm): serv langeb nurga algusele.
            box.Holes.Add(New TubeHole With {.Kind = TubeHoleKind.Square, .X = 160, .Turn = 270, .Length = 30, .Width = 48})
            box.EndCut = New TubeEnd With {.Kind = TubeEndKind.Miter, .Angle = 30, .Turn = 0}
            CheckTube(box, folder, "nelikanttoru")
            ' Pressitud alumiiniumtoru terava nurgaga: sisenurk on omaette väikese ümardusega.
            Dim sharp = TubePart.Box(50, 30, 2, 250, 0.2)
            Expect(Math.Abs(New TubeSection(sharp).WallArea() - ((50 * 30 - (4 - Math.PI) * 0.04) - (46 * 26 - (4 - Math.PI) * 0.01))) < 0.01, "terava nurgaga toru ristlõige")
            sharp.StartCut = New TubeEnd With {.Kind = TubeEndKind.Miter, .Angle = 45, .Turn = 0}
            sharp.Holes.Add(New TubeHole With {.Kind = TubeHoleKind.Round, .X = 120, .Turn = 0, .Length = 12, .Through = True})
            CheckTube(sharp, folder, "terava nurgaga toru")
            Dim joined = TubePart.Round(48.3, 3, 400)
            joined.StartCut = New TubeEnd With {.Kind = TubeEndKind.Saddle, .MateDiameter = 60.3, .MateAngle = 60, .Turn = 180}
            joined.EndCut = New TubeEnd With {.Kind = TubeEndKind.Saddle, .MateDiameter = 48.3, .MateAngle = 90, .Turn = 45}
            For k = 0 To 7
                joined.Holes.Add(New TubeHole With {.Kind = CType(k Mod 3, TubeHoleKind), .X = 90 + 30 * k, .Turn = 45 * k, .Length = 12, .Width = 8})
            Next
            CheckTube(joined, folder, "kahe sadulaga toru")

            ' Teostamatu toru: põhjus, mitte katkine fail.
            Dim bad = TubePart.Round(60, 3, 200)
            bad.Holes.Add(New TubeHole With {.X = 197, .Turn = 90, .Length = 10})
            Expect(bad.Problem().Contains("otsani"), "otsa ulatuv ava: " & bad.Problem())
            bad.Holes(0).X = 100 : bad.Holes(0).Length = 58
            Expect(bad.Problem().Contains("liiga lai"), "liiga lai ava: " & bad.Problem())
            bad.Holes(0).Length = 10
            bad.Holes.Add(New TubeHole With {.X = 105, .Turn = 90, .Length = 10})
            Expect(bad.Problem().Contains("kattub"), "kattuvad avad: " & bad.Problem())
            Expect(TubePart.Round(10, 6, 100).Problem() <> "" AndAlso New TubePart().Problem() <> "", "võimatu sein")
            Try
                TubeSolid.Write(bad, Path.Combine(folder, "halb.step"))
                Expect(False, "teostamatu toru kirjutati faili")
            Catch ex As InvalidDataException
            End Try

            ' Mõõdu lugemine.
            Dim shape As TubeShape, wide, tall, wall As Double
            Expect(TryTubeSize("60,3×3", shape, wide, tall, wall) AndAlso shape = TubeShape.Round AndAlso wide = 60.3 AndAlso wall = 3, "mõõt 60,3×3")
            Expect(TryTubeSize("60x40x3", shape, wide, tall, wall) AndAlso shape = TubeShape.Box AndAlso wide = 60 AndAlso tall = 40 AndAlso wall = 3, "mõõt 60x40x3")
            Expect(Not TryTubeSize("60", shape, wide, tall, wall) AndAlso Not TryTubeSize("a×b", shape, wide, tall, wall), "vigane mõõt")
            Expect(CommonRoundTubes.Concat(CommonBoxTubes).All(Function(text) TryTubeSize(text, shape, wide, tall, wall)), "mõõtude nimekiri")

            ' Teise programmi või CADability kordustega fail.
            Dim twice = Path.Combine(folder, "kordus.step")
            File.WriteAllText(twice, String.Join(vbLf, {"ISO-10303-21;", "HEADER;", "ENDSEC;", "DATA;", "#1=PRODUCT_CONTEXT('',#99,'mechanical');", "#2=CARTESIAN_POINT('',(0.,0.,0.));", "#3=DIRECTION('',(0.,0.,1.));", "#4=DIRECTION('',(1.,0.,0.));",
                "#5=AXIS2_PLACEMENT_3D('',#2,#3,#4);", "#10=ADVANCED_BREP_SHAPE_REPRESENTATION('a',(#50),#98);", "#11=PRODUCT_DEFINITION_SHAPE('','',#97);", "#12=SHAPE_DEFINITION_REPRESENTATION(#11,#10);",
                "#20=REPRESENTATION_MAP(#5,#10);", "#21=MAPPED_ITEM('',#20,#5);", "#22=SHAPE_REPRESENTATION('',(#21,#5),#98);", "#23=PRODUCT('','','',(#1));", "#24=PRODUCT_DEFINITION_FORMATION('','',#23);", "#25=PRODUCT_DEFINITION('','',#24,#96);",
                "#26=PRODUCT_DEFINITION_SHAPE('','',#25);", "#27=SHAPE_DEFINITION_REPRESENTATION(#26,#22);", "ENDSEC;", "END-ISO-10303-21;", ""}))
            Expect(StepTidy.DropRepeatedBodies(twice), "korduv koost jäi alles")
            Dim left = File.ReadAllText(twice)
            Expect(Not left.Contains("MAPPED_ITEM") AndAlso left.Contains("#12=") AndAlso Not left.Contains("#23=") AndAlso Not StepTidy.DropRepeatedBodies(twice), "koostu eemaldamine")
            ' Koostus on ka joon: koost jääb terveks (CADability loeb tagasi ainult selle), keha eraldi toode kaob.
            File.WriteAllText(twice, String.Join(vbLf, {"ISO-10303-21;", "HEADER;", "ENDSEC;", "DATA;", "#2=CARTESIAN_POINT('',(0.,0.,0.));", "#3=DIRECTION('',(0.,0.,1.));", "#4=DIRECTION('',(1.,0.,0.));", "#5=AXIS2_PLACEMENT_3D('',#2,#3,#4);",
                "#10=ADVANCED_BREP_SHAPE_REPRESENTATION('a',(#50),#98);", "#11=PRODUCT_DEFINITION_SHAPE('','',#97);", "#12=SHAPE_DEFINITION_REPRESENTATION(#11,#10);", "#20=REPRESENTATION_MAP(#5,#10);", "#21=MAPPED_ITEM('',#20,#5);",
                "#22=SHAPE_REPRESENTATION('',(#21,#30,#5),#98);", "#26=PRODUCT_DEFINITION_SHAPE('','',#96);", "#27=SHAPE_DEFINITION_REPRESENTATION(#26,#22);", "#30=GEOMETRIC_CURVE_SET('',(#31));", "ENDSEC;", "END-ISO-10303-21;", ""}))
            Dim mixed = If(StepTidy.DropRepeatedBodies(twice), File.ReadAllText(twice), "muutmata")
            Expect(mixed.Contains("#22=SHAPE_REPRESENTATION('',(#21,#30,#5),#98);") AndAlso mixed.Contains("#21=MAPPED_ITEM") AndAlso mixed.Contains("#10=ADVANCED_BREP") AndAlso Not mixed.Contains("#12=") AndAlso Not mixed.Contains("#11=") AndAlso mixed.Contains("#27="), "koost joonega jääb, keha eraldi toode kaob: " & mixed)
            Expect(Not StepTidy.DropRepeatedBodies(twice), "teist korda ei ole midagi eemaldada")
        Finally
            Directory.Delete(folder, True)
        End Try
        Console.WriteLine("PASS: toru (STEP, pilt, laotus, mõõdud).")
    End Sub
End Module
