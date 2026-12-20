Imports System.Globalization
Imports System.IO
Imports System.Text
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables
Imports DxfSorter.Laser

''' <summary>Laseri ohutuskontrollid, 1.13.32 (ülevaatus 20.12.2026): programm ei jäta midagi vaikselt välja. Splain/ellips annab
''' kaared (FitPiece märk), lahtine ava kontuuri sees → Kontrolli, välja jäetud ja peidetud objektid loetakse kokku, kontrollimata
''' jäänud sammud ja võõras ühik on kokkuvõttes, eri kohas avadega detailid ei ole korduv vaade, Aluzink ja RSt 37-2 ei lähe
''' alumiiniumi / roostevaba kausta, laserivalmis faili võib uuesti läbi lasta, topeltkaared ja -ringid eemaldatakse.
''' Sünteetilised joonised, kliendi andmeid pole.</summary>
Friend Module LaserSafetyRegression
    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Laseri ohutus: " & message)
    End Sub

    Public Sub Run()
        Dim root = Directory.CreateTempSubdirectory("lehemeister-laseri-ohutus-test-").FullName
        Try
            Dim worst = CurvesBecomeArcs()
            LooseHole(root)
            LeftOutAndHidden(root)
            UncheckedSteps()
            SkippedAndUnits(root)
            HolePositions(root)
            Materials()
            SecondPass()
            DuplicateCurves()
            Console.WriteLine("PASS: laseri ohutus — veerandring ja ellips kaarteks (hälve " & worst.ToString("0.####", CultureInfo.InvariantCulture) &
                              " mm), lahtine ava kontuuri sees → Kontrolli, välja jäetud (3D-polüjoon, MLINE, SOLID) ja peidetud kihi objektid loetud, " &
                              "eelvaatest puuduv objekt ja tolliühik → KONTROLLI, kontrollimata lahtised otsad ja liitmata sirged kokkuvõttes, " &
                              "eri kohas avadega detailid eraldi, Aluzink / RSt 37-2 põhikausta, laserivalmis fail teist korda läbi (paindejoon alles), topeltkaar ja -ring väljas")
        Finally
            Try
                Directory.Delete(root, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub

    Private Function Distance(entity As EntityObject, p As Vector2) As Double
        If TypeOf entity Is Line Then
            Dim line = DirectCast(entity, Line)
            Dim a As New Vector2(line.StartPoint.X, line.StartPoint.Y), b As New Vector2(line.EndPoint.X, line.EndPoint.Y)
            Dim d = b - a
            Dim t = If((d.X * d.X + d.Y * d.Y) < 0.000000001, 0, Math.Max(0, Math.Min(1, Vector2.DotProduct(p - a, d) / (d.X * d.X + d.Y * d.Y))))
            Return (a + d * t - p).Modulus()
        End If
        Dim arc = DirectCast(entity, Arc)
        Dim c As New Vector2(arc.Center.X, arc.Center.Y)
        Dim angle = Math.Atan2(p.Y - c.Y, p.X - c.X) * 180 / Math.PI
        Dim sweep = ((arc.EndAngle - arc.StartAngle) Mod 360 + 360) Mod 360
        Dim offset = ((angle - arc.StartAngle) Mod 360 + 360) Mod 360
        If offset <= sweep Then Return Math.Abs((p - c).Modulus() - arc.Radius)
        Dim s = c + New Vector2(Math.Cos(arc.StartAngle * Math.PI / 180), Math.Sin(arc.StartAngle * Math.PI / 180)) * arc.Radius
        Dim e = c + New Vector2(Math.Cos(arc.EndAngle * Math.PI / 180), Math.Sin(arc.EndAngle * Math.PI / 180)) * arc.Radius
        Return Math.Min((p - s).Modulus(), (p - e).Modulus())
    End Function

    ' 1. Veerandring (ratsionaalne splain, R50) ja ellips 40 x 20: vähemalt üks kaar, hälve algkõverast tolerantsi piires.
    Private Function CurvesBecomeArcs() As Double
        Dim limit = LaserReady.CurveTolerance + 0.005
        Dim quarter As New DxfDocument()
        quarter.Entities.Add(New Line(New Vector2(0, 50), New Vector2(0, 0)))
        quarter.Entities.Add(New Line(New Vector2(0, 0), New Vector2(50, 0)))
        quarter.Entities.Add(New Spline(New List(Of Vector3) From {New Vector3(50, 0, 0), New Vector3(50, 50, 0), New Vector3(0, 50, 0)},
                                        New List(Of Double) From {1, Math.Sqrt(2) / 2, 1}, 2))
        Dim info As LaserReady.Summary = Nothing
        Dim result = LaserReady.Convert(quarter, info)
        Dim all = result.Entities.All.ToList()
        Dim arcs = all.OfType(Of Arc)().ToList()
        Expect(Not all.Any(Function(e) TypeOf e Is Spline) AndAlso info.CurvesConverted = 1 AndAlso info.OpenEnds = 0, "veerandring: splain teisendatud ja kontuur suletud – " & info.Text())
        Expect(arcs.Count >= 1, "veerandring peab andma vähemalt ühe kaare; leiti " & arcs.Count & " kaart ja " & all.OfType(Of Line)().Count() & " sirget")
        Expect(all.Count <= 6, "veerandring: paar kaart, mitte sadu lühikesi sirgeid; leiti " & all.Count & " objekti")
        Expect(arcs.All(Function(a) Math.Abs(a.Radius - 50) < 0.5), "veerandringi kaare raadius 50; leiti " & String.Join(", ", arcs.Select(Function(a) a.Radius.ToString("0.###", CultureInfo.InvariantCulture))))
        Dim worst = 0.0
        For i = 0 To 360
            Dim angle = Math.PI / 2 * i / 360
            Dim p As New Vector2(50 * Math.Cos(angle), 50 * Math.Sin(angle))
            worst = Math.Max(worst, all.Min(Function(e) Distance(e, p)))
        Next
        Expect(worst <= limit, "veerandringi hälve " & worst.ToString("0.####", CultureInfo.InvariantCulture) & " mm")

        ' Ellips ristküliku 60 x 40 sees (ristkülik määrab nullpunkti täpselt): keskpunkt (30, 20), poolteljed 20 ja 10.
        Dim oval As New DxfDocument()
        AddRectangle(oval, 70, 40, 60, 40)
        oval.Entities.Add(New Ellipse(New Vector2(100, 60), 40, 20))
        result = LaserReady.Convert(oval, info)
        all = result.Entities.All.ToList()
        arcs = all.OfType(Of Arc)().ToList()
        Expect(Not all.Any(Function(e) TypeOf e Is Ellipse) AndAlso info.CurvesConverted = 1 AndAlso info.OpenEnds = 0, "ellips teisendatud ja suletud – " & info.Text())
        Expect(arcs.Count >= 1, "ellips peab andma vähemalt ühe kaare; leiti " & arcs.Count & " kaart ja " & all.OfType(Of Line)().Count() & " sirget")
        Expect(all.Count < 100, "ellips: kaared, mitte sadu lühikesi sirgeid; leiti " & all.Count & " objekti")
        Dim curved = all.Where(Function(e) Not (TypeOf e Is Line AndAlso (DirectCast(e, Line).EndPoint - DirectCast(e, Line).StartPoint).Modulus() > 30)).ToList()
        For i = 0 To 720
            Dim angle = 2 * Math.PI * i / 720
            Dim p As New Vector2(30 + 20 * Math.Cos(angle), 20 + 10 * Math.Sin(angle))
            worst = Math.Max(worst, curved.Min(Function(e) Distance(e, p)))
        Next
        Expect(worst <= limit, "ellipsi hälve " & worst.ToString("0.####", CultureInfo.InvariantCulture) & " mm")
        Return worst
    End Function

    Private Sub AddText(document As DxfDocument, value As String, x As Double, y As Double, Optional rotation As Double = 0)
        document.Entities.Add(New Text(value, New Vector2(x, y), 3.5) With {.Alignment = TextAlignment.MiddleCenter, .Rotation = rotation})
    End Sub

    Private Sub AddRectangle(document As DxfDocument, x As Double, y As Double, w As Double, h As Double)
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(x, y), New Polyline2DVertex(x + w, y), New Polyline2DVertex(x + w, y + h), New Polyline2DVertex(x, y + h)}, True))
    End Sub

    ' Raamiga leht mõõtkavas 1:2: detail 100 x 50 (= 200 x 100 mm), kaks ringava ja lahti võetud mõõdud (joon + arv), külgvaade.
    Private Function Plate() As DxfDocument
        Dim document As New DxfDocument()
        AddRectangle(document, 0, 0, 420, 297)
        AddText(document, "MÕÕTKAVA 1:2", 330, 20)
        AddText(document, "Materjal S355MC", 330, 30)
        AddText(document, "Paksus 5", 330, 40)
        AddText(document, "Joonestas X", 330, 50)
        AddRectangle(document, 50, 100, 100, 50)
        document.Entities.Add(New Circle(New Vector2(70, 125), 5))
        document.Entities.Add(New Circle(New Vector2(130, 125), 5))
        AddRectangle(document, 50, 170, 100, 2.5)
        document.Entities.Add(New Line(New Vector2(50, 90), New Vector2(150, 90)))
        AddText(document, "200", 100, 92.5)
        document.Entities.Add(New Line(New Vector2(40, 100), New Vector2(40, 150)))
        AddText(document, "100", 37.5, 125, 90)
        document.Entities.Add(New Line(New Vector2(70, 160), New Vector2(130, 160)))
        AddText(document, "120", 100, 162.5)
        Return document
    End Function

    Private Function Saved(document As DxfDocument, root As String, name As String) As String
        Dim target = Path.Combine(root, name)
        document.Save(target)
        Return target
    End Function

    ' 2. Ruut + kandiline ava neljast sirgest: suletud ava on ava; kui ava kontuuris on 0,5 vahe, siis ava kaob ja detail läheb Kontrolli.
    Private Sub LooseHole(root As String)
        For Each gap In {0.0, 0.5}
            Dim document = Plate()
            document.Entities.Add(New Line(New Vector2(95, 120), New Vector2(105, 120)))
            document.Entities.Add(New Line(New Vector2(105, 120), New Vector2(105, 130)))
            document.Entities.Add(New Line(New Vector2(105, 130), New Vector2(95, 130)))
            document.Entities.Add(New Line(New Vector2(95, 130), New Vector2(95, 120 + gap)))
            Dim drawing = LaserPrep.Analyze(Saved(document, root, If(gap = 0, "ava-suletud.dxf", "ava-lahti.dxf")))
            Expect(drawing.Parts.Count = 1, "ava (vahe " & gap & "): üks detail; leiti " & drawing.Parts.Count)
            Dim part = drawing.Parts(0)
            If gap = 0 Then
                Expect(part.HoleCount = 3 AndAlso part.Status = LaserStatus.Ok, "suletud kandiline ava: 3 ava ja OK; leiti " & part.HoleCount & " – " & String.Join(" / ", part.Notes))
            Else
                Expect(part.HoleCount = 2, "lahtine ava ei ole ava; leiti " & part.HoleCount)
                Expect(part.Status = LaserStatus.Check AndAlso part.Notes.Any(Function(n) n.StartsWith("KONTROLLI: 4 lahtist joont kontuuri sees", StringComparison.Ordinal)),
                       "lahtine ava → Kontrolli ja märkus arvuga: " & String.Join(" / ", part.Notes))
            End If
        Next
    End Sub

    ' 3. LaserReady: tundmatud tüübid loetakse kokku, peidetud kihi ja nähtamatud objektid ei lähe lõikekihile; eelvaatest puuduv
    ' objekt (vana DXF-i ellips) ja 5. lähtejoonise tolliühik annavad kokkuvõttesse KONTROLLI.
    Private Sub LeftOutAndHidden(root As String)
        Dim document As New DxfDocument()
        Dim off As New Layer("VALJAS") With {.IsVisible = False}
        Dim frozen As New Layer("KYLMUTATUD") With {.IsFrozen = True}
        AddRectangle(document, 0, 0, 100, 50)
        document.Entities.Add(New Polyline3D(New List(Of Vector3) From {New Vector3(10, 10, 0), New Vector3(20, 10, 0), New Vector3(20, 20, 5)}))
        document.Entities.Add(New MLine(New List(Of Vector2) From {New Vector2(30, 10), New Vector2(40, 10)}))
        document.Entities.Add(New Solid(New Vector2(50, 10), New Vector2(60, 10), New Vector2(55, 20)))
        document.Entities.Add(New Line(New Vector2(10, 30), New Vector2(90, 30)) With {.Layer = off})
        document.Entities.Add(New Circle(New Vector2(70, 25), 5) With {.Layer = frozen})
        document.Entities.Add(New Circle(New Vector2(30, 35), 5) With {.IsVisible = False})
        Dim info As LaserReady.Summary = Nothing
        Dim result = LaserReady.Convert(document, info)
        Dim text = info.Text()
        Expect(info.CutCount = 4 AndAlso result.Entities.All.Count() = 4, "lõikekihil ainult ristküliku 4 sirget; leiti " & info.CutCount & " – " & text)
        Expect(info.LeftOut.Count = 3 AndAlso info.LeftOut.Values.Sum() = 3 AndAlso info.LeftOut.ContainsKey("3D-polüjoon") AndAlso info.LeftOut.ContainsKey("MLINE") AndAlso info.LeftOut.ContainsKey("SOLID"),
               "välja jäetud 3D-polüjoon, MLINE ja SOLID loetud: " & text)
        Expect(text.Contains("KONTROLLI: jäeti välja 3 objekti:"), "välja jäetud objektide arv kokkuvõttes: " & text)
        Expect(info.HiddenLayerSkipped = 3 AndAlso text.Contains("peidetud kihtidelt 3 objekti välja jäetud"), "peidetud kihi ja nähtamatud objektid: " & text)
        Expect(info.SourceUnits = "" AndAlso info.PreviewMissing = 0, "määramata ühik ei anna hoiatust: " & text)

        ' Tolliühikuga lähtejoonis: ühikut ei teisendata vaikselt.
        Dim inches As New DxfDocument()
        inches.DrawingVariables.InsUnits = Units.DrawingUnits.Inches
        AddRectangle(inches, 0, 0, 10, 5)
        LaserReady.Convert(inches, info)
        Expect(info.SourceUnits = "toll" AndAlso info.Text().Contains("KONTROLLI: lähtejoonise ühik on toll"), "tolliühik kokkuvõttes: " & info.Text())

        ' Versioonita (vana) DXF: eelvaade ei loe ellipsit, see ei jõua laserivalmis faili → KONTROLLI arvuga.
        Dim legacy As New StringBuilder()
        Dim add = Sub(code As Integer, value As String) legacy.Append(code.ToString(CultureInfo.InvariantCulture)).Append(vbCrLf).Append(value).Append(vbCrLf)
        add(0, "SECTION") : add(2, "ENTITIES")
        For Each side In {(0, 0, 100, 0), (100, 0, 100, 50), (100, 50, 0, 50), (0, 50, 0, 0)}
            add(0, "LINE") : add(8, "0")
            add(10, side.Item1.ToString(CultureInfo.InvariantCulture)) : add(20, side.Item2.ToString(CultureInfo.InvariantCulture))
            add(11, side.Item3.ToString(CultureInfo.InvariantCulture)) : add(21, side.Item4.ToString(CultureInfo.InvariantCulture))
        Next
        add(0, "ELLIPSE") : add(8, "0") : add(10, "50") : add(20, "25") : add(30, "0") : add(11, "20") : add(21, "0") : add(31, "0") : add(40, "0.5") : add(41, "0") : add(42, "6.283185307179586")
        add(0, "ENDSEC") : add(0, "EOF")
        Dim legacyPath = Path.Combine(root, "vana.dxf")
        File.WriteAllText(legacyPath, legacy.ToString(), Encoding.ASCII)
        Dim plan = DrawingCleaner.Analyze(legacyPath, New CleaningOptions())
        Dim exported = LaserReady.Export(plan, Path.Combine(root, "vana laser.dxf"))
        Expect(plan.KeptCount = 5 AndAlso exported.CutCount = 4, "vana DXF: 5 objekti puhastatud joonisel, 4 laserivalmis failis; leiti " & plan.KeptCount & " ja " & exported.CutCount)
        Expect(exported.PreviewMissing = 1 AndAlso exported.Text().Contains("KONTROLLI: 1 puhastatud joonise objekti ei jõudnud laserivalmis faili"), "eelvaatest puuduv ellips: " & exported.Text())
    End Sub

    ' 4. Üle piiri: lahtisi otsi ei kontrollita (OpenEnds = -1) ja kattuvaid sirgeid ei liideta – kokkuvõte peab seda ütlema.
    Private Sub UncheckedSteps()
        Dim document As New DxfDocument()
        For i = 0 To LaserReady.OverlapLimit + 99
            document.Entities.Add(New Line(New Vector2(i * 2, 0), New Vector2(i * 2 + 1, 1)))
        Next
        Dim info As LaserReady.Summary = Nothing
        LaserReady.Convert(document, info)
        Dim text = info.Text()
        Expect(info.OpenEnds = -1 AndAlso text.Contains("KONTROLLI: lahtisi otsi ei kontrollitud: liiga palju jooni"), "kontrollimata lahtised otsad kokkuvõttes: " & text)
        Expect(info.OverlapNotMerged AndAlso text.Contains("KONTROLLI: kattuvaid sirgeid ei liidetud: üle 6000 joone"), "liitmata kattuvad sirged kokkuvõttes: " & text)
        Dim small As New DxfDocument()
        AddRectangle(small, 0, 0, 10, 5)
        LaserReady.Convert(small, info)
        Expect(info.OpenEnds = 0 AndAlso Not info.OverlapNotMerged AndAlso Not info.Text().Contains("KONTROLLI"), "tavalisel joonisel hoiatust ei ole: " & info.Text())
    End Sub

    ' 5. LaserPrep: lugeja kõrvale jäetud objektid ja võõras ühik. Peidetud kihi joon ja mõõdujooned on teadmiseks (detail jääb OK);
    ' tundmatu geomeetria (3DFACE) ja tolliühik viivad detaili Kontrolli.
    Private Sub SkippedAndUnits(root As String)
        Dim hidden = Plate()
        hidden.Entities.Add(New Line(New Vector2(60, 110), New Vector2(140, 110)) With {.Layer = New Layer("VALJAS") With {.IsVisible = False}})
        Dim drawing = LaserPrep.Analyze(Saved(hidden, root, "peidetud.dxf"))
        Expect(drawing.Parts.Count = 1 AndAlso drawing.Parts(0).Status = LaserStatus.Ok, "peidetud kihi joon ei vii detaili Kontrolli: " & String.Join(" / ", drawing.Parts.SelectMany(Function(p) p.Notes)))
        Expect(drawing.Notes.Any(Function(n) n.StartsWith("Lõikesse ei läinud:", StringComparison.Ordinal) AndAlso n.Contains("peidetud kiht/objekt 1")), "peidetud objekt joonise märkustes: " & String.Join(" / ", drawing.Notes))

        Dim solid = Plate()
        solid.Entities.Add(New Face3D(New Vector3(60, 105, 0), New Vector3(70, 105, 0), New Vector3(70, 110, 0), New Vector3(60, 110, 0)))
        drawing = LaserPrep.Analyze(Saved(solid, root, "tundmatu.dxf"))
        Expect(drawing.Parts.Count = 1 AndAlso drawing.Parts(0).Status = LaserStatus.Check AndAlso drawing.Parts(0).Notes.Any(Function(n) n.StartsWith("KONTROLLI: lugeja jättis välja 1 objekti", StringComparison.Ordinal)),
               "tundmatu objekt → Kontrolli: " & String.Join(" / ", drawing.Parts.SelectMany(Function(p) p.Notes)) & " | " & String.Join(" / ", drawing.Notes))

        Dim inches = Plate()
        inches.DrawingVariables.InsUnits = Units.DrawingUnits.Inches
        drawing = LaserPrep.Analyze(Saved(inches, root, "tollid.dxf"))
        Expect(drawing.Parts.Count = 1 AndAlso drawing.Parts(0).Status = LaserStatus.Check AndAlso drawing.Parts(0).Notes.Any(Function(n) n.StartsWith("KONTROLLI: joonise ühik on toll", StringComparison.Ordinal)),
               "tolliühik → Kontrolli: " & String.Join(" / ", drawing.Parts.SelectMany(Function(p) p.Notes)))
    End Sub

    ' 6. Kaks sama pindala, ümbermõõdu ja avade arvuga plaati: avad eri kohas → kaks detaili; peegelpildis ava → sama detail kaks korda.
    Private Sub HolePositions(root As String)
        For Each secondHole In {50.0, 80.0}
            Dim document As New DxfDocument()
            AddRectangle(document, 0, 0, 100, 50)
            document.Entities.Add(New Circle(New Vector2(20, 25), 5))
            AddRectangle(document, 200, 0, 100, 50)
            document.Entities.Add(New Circle(New Vector2(200 + secondHole, 25), 5))
            Dim drawing = LaserPrep.Analyze(Saved(document, root, "avad-" & secondHole.ToString(CultureInfo.InvariantCulture) & ".dxf"))
            If secondHole = 50 Then
                Expect(drawing.Parts.Count = 2 AndAlso drawing.Parts.All(Function(p) p.Copies = 1 AndAlso p.HoleCount = 1), "avad eri kohas → kaks detaili; leiti " & drawing.Parts.Count)
            Else
                Expect(drawing.Parts.Count = 1 AndAlso drawing.Parts(0).Copies = 2, "peegelpildis ava → üks detail kaks korda; leiti " & drawing.Parts.Count)
            End If
        Next
    End Sub

    ' 7. Materjali alamkaust: Aluzink ei ole alumiinium, RSt 37-2 ei ole roostevaba.
    Private Sub Materials()
        For Each sample In {("ALUZINK", ""), ("Aluzinc AZ150", ""), ("AluZn 185", ""), ("Alu-Zink", ""), ("VALUTERAS", ""), ("RSt 37-2", ""), ("RST 37-2", ""), ("RSt 34", ""), ("RST37-2", ""),
                            ("RST", "a"), ("RST 304", "a"), ("RST 1.4301", "a"), ("ALU", "al"), ("ALU 5754", "al"), ("ALUMIINIUM", "al"), ("Alumiinium AW-5754", "al"), ("AISI 304", "a"), ("S355", "")}
            Expect(MaterialFolders.ForMaterial(sample.Item1) = sample.Item2, "materjali '" & sample.Item1 & "' alamkaust peab olema '" & sample.Item2 & "', oli '" & MaterialFolders.ForMaterial(sample.Item1) & "'")
        Next
    End Sub

    ' 8. Laserivalmis fail uuesti läbi: kiht YELLOW + katkendjoon on paindejoon, mitte peidetud joon.
    Private Sub SecondPass()
        Dim document As New DxfDocument()
        AddRectangle(document, 500, 300, 200, 100)
        document.Entities.Add(New Line(New Vector2(600, 300), New Vector2(600, 400)) With {.Layer = New Layer("DOWN_CENTERLINES") With {.Linetype = Linetype.Center}})
        Dim first As LaserReady.Summary = Nothing
        Dim ready = LaserReady.Convert(document, first)
        Expect(first.BendCount = 1 AndAlso first.CutCount = 4, "esimene läbimine: 4 lõikejoont ja 1 paindejoon – " & first.Text())
        Dim reloaded As DxfDocument
        Using buffer As New MemoryStream()
            Expect(ready.Save(buffer), "laserivalmis faili salvestamine")
            buffer.Position = 0
            reloaded = DxfDocument.Load(buffer)
        End Using
        Dim second As LaserReady.Summary = Nothing
        Dim again = LaserReady.Convert(reloaded, second)
        Expect(second.BendCount = 1 AndAlso second.HiddenRemoved = 0 AndAlso second.CutCount = 4, "teine läbimine: paindejoon alles, midagi ei eemaldatud – " & second.Text())
        Dim bend = again.Entities.All.Where(Function(e) e.Layer.Name = LaserReady.BendLayer).OfType(Of Line)().Single()
        Expect(Math.Abs(bend.StartPoint.X - 100) < 0.0001 AndAlso Math.Abs(bend.EndPoint.X - 100) < 0.0001, "teine läbimine: paindejoon samas kohas (x = 100)")
        ' Pidevjoon kihil YELLOW (võõras joonis) on endiselt lõikejoon.
        Dim foreign As New DxfDocument()
        AddRectangle(foreign, 0, 0, 10, 5)
        foreign.Entities.Add(New Circle(New Vector2(5, 2.5), 1) With {.Layer = New Layer("YELLOW")})
        LaserReady.Convert(foreign, second)
        Expect(second.BendCount = 0 AndAlso second.CutCount = 5, "pidevjoon kihil YELLOW jääb lõikejooneks – " & second.Text())
    End Sub

    ' 9. Topeltkaar ja -ring: üks jääb alles; topeltkaar ei peida lahtist otsa.
    Private Sub DuplicateCurves()
        Dim document As New DxfDocument()
        document.Entities.Add(New Line(New Vector2(0, 0), New Vector2(0, 50)))
        For copy = 1 To 2
            document.Entities.Add(New Arc(New Vector2(0, 25), 25, 270, 90))
            document.Entities.Add(New Circle(New Vector2(10, 25), 3))
        Next
        Dim info As LaserReady.Summary = Nothing
        Dim result = LaserReady.Convert(document, info)
        Expect(info.DuplicatesRemoved = 2 AndAlso info.CutCount = 3 AndAlso info.OpenEnds = 0 AndAlso info.Text().Contains("eemaldatud 2 topeltkaart/-ringi"), "topeltkaar ja -ring eemaldatud: " & info.Text())
        Expect(result.Entities.All.OfType(Of Arc)().Count() = 1 AndAlso result.Entities.All.OfType(Of Circle)().Count() = 1, "alles üks kaar ja üks ring")
        Dim open As New DxfDocument()
        open.Entities.Add(New Arc(New Vector2(0, 25), 25, 270, 90))
        open.Entities.Add(New Arc(New Vector2(0, 25), 25, 270, 90))
        LaserReady.Convert(open, info)
        Expect(info.OpenEnds = 2 AndAlso info.Text().Contains("KONTROLLI: 2 lahtist otsa"), "topeltkaar ei ole ühendus: lahtisi otsi 2, leiti " & info.OpenEnds)
    End Sub
End Module
