Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

''' <summary>1.13.80: puuduvate mõõtude ettepanek (AutoDimensions), mõõtkava joonise mõõtudest, mõõdud DXF-is, külgvaate profiil ja pingi
''' programmi (.bpx) tagasilugemine. Sünteetiline joonis, kliendi andmeid pole.</summary>
Friend Module DimensionRegression
    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Mõõtude lisamine: " & message)
    End Sub

    Private Function Near(a As Double, b As Double, Optional tolerance As Double = 0.02) As Boolean
        Return Math.Abs(a - b) <= tolerance
    End Function

    ' L-profiil 100 × 60, t 5, siseraadius 5, nurk 90°, joonisel mõõtkavas 1:2; ava telg 30 mm painde välisnurgast.
    Private Sub AddProfile(document As DxfDocument, x As Double, y As Double, k As Double)
        Dim put = Sub(x1 As Double, y1 As Double, x2 As Double, y2 As Double) document.Entities.Add(New Line(New Vector2(x + x1 * k, y + y1 * k), New Vector2(x + x2 * k, y + y2 * k)))
        put(0, 0, 90, 0) : put(0, 5, 90, 5) : put(0, 0, 0, 5)
        put(100, 10, 100, 60) : put(95, 10, 95, 60) : put(95, 60, 100, 60)
        document.Entities.Add(New Arc(New Vector2(x + 90 * k, y + 10 * k), 10 * k, 270, 360))
        document.Entities.Add(New Arc(New Vector2(x + 90 * k, y + 10 * k), 5 * k, 270, 360))
        document.Entities.Add(New Line(New Vector2(x + 70 * k, y - 4 * k), New Vector2(x + 70 * k, y + 9 * k)) With {.Linetype = Linetype.Center})
    End Sub

    Public Sub Run()
        Dim root = Directory.CreateTempSubdirectory("lehemeister-moodud-test-").FullName
        Try
            ' Külgvaade.
            Dim side As New DxfDocument()
            AddProfile(side, 40, 30, 0.5)
            Dim sideFile = Path.Combine(root, "kulg.dxf")
            side.Save(sideFile)
            Dim why As String = Nothing
            Dim sidePlan = DrawingCleaner.AnalyzeForViewing(sideFile, why)
            Dim scene = sidePlan.Scene()
            Dim items = AutoDimensions.Propose(scene, 30, 20, 100, 70, 2, 2.5)
            Dim values = items.Where(Function(i) i.Kind = DimensionKind.Linear).Select(Function(i) Math.Round(i.Value, 2)).ToList()
            Expect(values.Contains(100) AndAlso values.Contains(60) AndAlso values.Contains(5) AndAlso values.Contains(30), "külgvaates 100, 60, paksus 5 ja ava telg 30; leiti " & String.Join(" ", values))
            Expect(items.Any(Function(i) i.Kind = DimensionKind.Angle AndAlso Near(i.Value, 90) AndAlso Not i.Chosen), "täisnurk leitakse, aga vaikimisi joonisele ei panda")
            Dim profile = AutoDimensions.FindBentProfile(scene, 2, why)
            Expect(profile IsNot Nothing AndAlso profile.Sides.Count = 2 AndAlso Near(profile.Sides(0), 100) AndAlso Near(profile.Sides(1), 60) AndAlso Near(profile.Angles(0), 90) AndAlso Near(profile.Thickness, 5),
                   "külgvaate profiil 100 | 60, +90°, t 5: " & If(profile Is Nothing, why, String.Join("|", profile.Sides) & " / " & String.Join("|", profile.Angles)))

            ' Mõõdud DXF-is: päris DIMENSION, puhastaja eemaldab need, algfail ei muutu.
            Dim before = File.ReadAllBytes(sideFile)
            Dim target = Path.Combine(root, "kulg_moodud.dxf")
            DimensionDxf.Save(sidePlan, items, 2, 2.5, target)
            Dim written = DxfDocument.Load(target)
            Expect(written.Entities.Dimensions.Count() = items.Where(Function(i) i.Chosen).Count(), "iga valitud mõõt on DXF-is mõõduobjektina")
            Expect(written.Entities.Dimensions.OfType(Of LinearDimension)().All(Function(d) values.Any(Function(v) Near(v, d.Measurement * d.Style.DimScaleLinear, 0.02))), "mõõduobjekti pikkus × mõõtkava on sama arv, mis kirjas")
            Dim cleaned = DrawingCleaner.Analyze(target, New CleaningOptions()).Scene()
            Expect(cleaned.Entities.Count = scene.Entities.Count, "puhastaja eemaldab lisatud mõõdud ja jätab kontuuri: " & cleaned.Entities.Count & " / " & scene.Entities.Count)
            Expect(before.SequenceEqual(File.ReadAllBytes(sideFile)), "algfail ei muutu")
            Dim refused = False
            Try
                DimensionDxf.Save(sidePlan, items, 2, 2.5, sideFile)
            Catch ex As IOException
                refused = True
            End Try
            Expect(refused, "algfaili üle ei kirjutata")

            ' Tasapinnaline vaade: plaat 200 × 100 kahe Ø10 avaga; laius 200 on joonisel juba kirjas.
            Dim plate As New DxfDocument()
            For Each edge In {(0.0, 0.0, 200.0, 0.0), (200.0, 0.0, 200.0, 100.0), (200.0, 100.0, 0.0, 100.0), (0.0, 100.0, 0.0, 0.0)}
                plate.Entities.Add(New Line(New Vector2(edge.Item1, edge.Item2), New Vector2(edge.Item3, edge.Item4)))
            Next
            plate.Entities.Add(New Circle(New Vector2(40, 50), 5)) : plate.Entities.Add(New Circle(New Vector2(160, 50), 5))
            plate.Entities.Add(New Text("200", New Vector2(95, 115), 4))
            Dim plateFile = Path.Combine(root, "plaat.dxf")
            plate.Save(plateFile)
            Dim found = AutoDimensions.Propose(DrawingCleaner.AnalyzeForViewing(plateFile, why).Scene(), -20, -20, 230, 130, 1, 4)
            Dim width = found.Single(Function(i) i.Label = "Laius")
            Expect(Near(width.Value, 200) AndAlso width.Existing AndAlso Not width.Chosen, "joonisel olev laius 200 märgitakse olemasolevaks")
            Expect(found.Any(Function(i) i.Kind = DimensionKind.Diameter AndAlso i.Text = "2xØ10"), "kaks ava ühe mõõduna 2xØ10")
            Expect(found.Where(Function(i) i.Label = "Vahe X").Select(Function(i) Math.Round(i.Value)).SequenceEqual({40.0, 120.0, 40.0}), "avade kohad 40 | 120 | 40")
            Expect(AutoDimensions.ValueText(187.94) = "187,9" AndAlso AutoDimensions.ValueText(8.01) = "8", "arvu kuju")

            ' Pingi programm välja ja tagasi (Xpert 150): külg üle 90° ei sega, suund alla on märgiga.
            Dim settings As New BpxSettings With {.Name = "proov", .Thickness = 3, .Machine = BpxExport.Xpert150Machine, .Material = "Hardox400-450", .UpperTool = "P07R-175", .LowerTool = "V24-85°"}
            Dim program = Path.Combine(root, "proov.bpx")
            BpxExport.WriteProfile(program, {40.5, 100.25, 30}, {90, -35.5}, 250, settings)
            Dim read = BpxImport.ReadProfile(program)
            Expect(read.Sides.SequenceEqual({40.5, 100.25, 30}) AndAlso read.Angles.SequenceEqual({90, -35.5}) AndAlso read.Thickness = 3 AndAlso read.Length = 250, "pingi programmi mõõdud ja nurgad tagasi")
            Expect(read.Material = "Hardox400-450" AndAlso read.LowerTool = "V24-85°" AndAlso read.PressMachine = Bending.PressBrakeMachine.Xpert150Name, "pingi programmi nimed tagasi")
            Expect(BpxExport.Xpert150Material("Hardox 400-450") = "Hardox400-450" AndAlso BpxExport.Xpert150Material("Hardox 500") = "Hardox500", "Hardoxi nimi pingi kujul (tühikuta)")
            ' Nimede mälu.
            Dim memoryFile = Path.Combine(root, "nimed", "pingi-nimed.csv")
            Dim memory As New PressNames(memoryFile)
            memory.Remember("Xpert 150", PressNames.LowerKind, "V80-80", "V80-80° H1", "V80-80°") : memory.Save()
            Expect(New PressNames(memoryFile).Find("Xpert 150", PressNames.LowerKind, "V80-80") = "V80-80° H1", "parandatud nimi jääb meelde")
            memory.Remember("Xpert 150", PressNames.LowerKind, "V80-80", "V80-80°", "V80-80°") : memory.Save()
            Expect(New PressNames(memoryFile).Find("Xpert 150", PressNames.LowerKind, "V80-80") Is Nothing, "vaikimisi nime juurde tagasi")
            FlatViewOnSheet()
            Console.WriteLine("PASS: mõõtude lisamine (külgvaade, plaat, olemasolev mõõt), mõõdud DXF-is, külgvaate profiil, lahtilaotus samalt lehelt, painde pikkus, pingi programm tagasi ja pingi nimed.")
        Finally
            Try
                Directory.Delete(root, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub

    ' PDF-leht 1:2: külgvaade 100 | 60, 40°, t 4; lahtilaotus trapetsina (paindejoon 50, laius 80…), ava telgjoontega ja positsiooninumbri ring.
    Private Sub FlatViewOnSheet()
        Dim scene As New DxfSorter.DrawingScene
        ' Külgvaade (paberil pool mõõdust): väliskülg all.
        Dim a = 40 * Math.PI / 180, k = 2 * Math.Tan(a / 2), ux = Math.Cos(a), uy = Math.Sin(a)
        Stroke(scene, 12, 20, 100, 70, 100, 70 + 30 * ux, 100 + 30 * uy, 70 + 30 * ux - 2 * uy, 100 + 30 * uy + 2 * ux, 70 - k, 102, 20, 102, 20, 100)
        ' Lahtilaotus: 98,8 + 58,8 mm; ülemine serv kaldu, paindejoon 45 mm.
        Dim bend = 120 + 49.4, right = bend + 29.4
        Stroke(scene, 12, 120, 20, right, 20, right, 40, 120, 45, 120, 20)
        Dim top = 45 - 5 * 49.4 / (right - 120)
        Stroke(scene, 12, bend, 20, bend, top)
        Stroke(scene, 6, 135, 30, 5) : Stroke(scene, 6, 127, 30, 143, 30) : Stroke(scene, 6, 135, 22, 135, 38)
        Stroke(scene, 6, 155, 32, 4)
        Dim profile = AutoDimensions.FindBentProfile(scene, 2)
        Expect(profile IsNot Nothing AndAlso profile.Sides.Count = 2 AndAlso Math.Abs(Math.Abs(profile.Angles(0)) - 40) < 0.1, "lehel on üks külgvaade 40°")
        Dim why As String = Nothing
        Dim flat = BentFlatView.Read(scene, profile, 2, why)
        Expect(flat IsNot Nothing, "lahtilaotus leitakse külgvaate järgi: " & why)
        Expect(flat.Marks.Count = 1 AndAlso Math.Abs(flat.Marks(0).Length - 2 * (top - 20)) < 0.05 AndAlso Math.Abs(flat.Marks(0).X1 - 98.8) < 0.05, "painde pikkus ja koht lahtilaotuse joonelt")
        Expect(flat.Blank.Holes.Count = 1 AndAlso Math.Abs(flat.Blank.Holes(0).Diameter - 20) < 0.05 AndAlso flat.Notes.Any(Function(n) n.Contains("ei loetud avaks")), "telgjoontega ring on ava, telgjoonteta ring ei ole")
        ' Teise mõõduga plaat samal lehel ei ole selle detaili lahtilaotus.
        For Each item In scene.Entities.Where(Function(e) e.Curves.Any(Function(c) Math.Abs(c.X1 - bend) < 0.01 AndAlso Math.Abs(c.X2 - bend) < 0.01))
            For Each c In item.Curves : c.X1 -= 6 : c.X2 -= 6 : c.Y2 = 45 - 5 * 43.4 / (right - 120) : Next
        Next
        Expect(BentFlatView.Read(scene, profile, 2) Is Nothing, "vales kohas joon ei ole paindejoon")
        ' Pealtvaade külgvaatega kohakuti annab painde pikkuse.
        Stroke(scene, 12, 20, 60, 70 + 30 * ux, 60, 70 + 30 * ux, 85, 20, 85, 20, 60) : Stroke(scene, 12, 70, 60, 70, 85)
        Stroke(scene, 12, 60, 60, 60, 85) : Stroke(scene, 12, 65, 60, 65, 85)
        Expect(Math.Abs(BentFlatView.BendLength(scene, profile, 2) - 50) < 0.1, "painde pikkus kohakuti vaatest")
    End Sub

    Private Sub Stroke(scene As DxfSorter.DrawingScene, weight As Double, ParamArray v As Double())
        Dim item As New DxfSorter.SceneEntity With {.Kind = "Joon", .Layer = "0", .Linetype = "CONTINUOUS", .Weight = weight}
        If v.Length = 3 Then
            item.Curves.Add(New Laser.LaserCurve With {.Kind = Laser.LaserCurveKind.Circle, .CX = v(0), .CY = v(1), .Radius = v(2), .X1 = v(0) + v(2), .Y1 = v(1), .X2 = v(0) + v(2), .Y2 = v(1)})
        Else
            For i = 0 To v.Length - 4 Step 2
                item.Curves.Add(New Laser.LaserCurve With {.Kind = Laser.LaserCurveKind.Line, .X1 = v(i), .Y1 = v(i + 1), .X2 = v(i + 2), .Y2 = v(i + 3)})
            Next
        End If
        scene.Entities.Add(item)
    End Sub

    ''' <summary>Kõik kausta .bpx-failid (ainult lugemine): mitu loetakse ja miks ülejäänud mitte.</summary>
    Public Sub Programs(folder As String)
        Dim good = 0
        Dim reasons As New Dictionary(Of String, Integer)
        For Each program In Directory.EnumerateFiles(folder, "*.bpx", SearchOption.AllDirectories)
            Try
                Dim ignored = BpxImport.ReadProfile(program)
                good += 1
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is IOException
                Dim key = ex.Message.Substring(0, Math.Min(80, ex.Message.Length))
                reasons(key) = If(reasons.ContainsKey(key), reasons(key), 0) + 1
            End Try
        Next
        Console.WriteLine("Loetud " & good & "; " & String.Join("; ", reasons.Select(Function(r) r.Value & "× " & r.Key)))
    End Sub
End Module
