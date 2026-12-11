Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.StepImport
Imports netDxf
Imports netDxf.Entities

''' <summary>Profiilijoonis (lõige + eestvaade, kasutaja soov 11.12.2026: PDF sama moodi kui STEP) sünteetilisel U-profiilil 30/80/30,
''' t 2, R2, mõõtkava 1:1: lõikest profiil, eestvaatest pikkus (mõõdutekst), ümarava ja ovaalava seinas; lahtilaotus BentSolidStep-i
''' K-teguriga, nii et 3D-mudeli lahtilaotus (STEP-i tee) annab tagasi joonise profiili. Katkestatud vaade: pikkus mõõdust, parempoolne
''' ava mõõdetakse paremast otsast.</summary>
Friend Module ProfileDrawingRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "ProfileDrawing-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Dim savedRules = BendRules.Active
        Try
            Dim facts = DrawingFacts.FromText("t=2mm R2 Ø10 1:1")
            Dim result = ProfileDrawing.Read(Drawing(False), facts)
            If result Is Nothing Then Throw New Exception("Profiilijoonist ei tuntud ära.")
            Dim sides = result.Profile.Flanges.Select(Function(f) f.Length).ToList()
            If sides.Count <> 3 OrElse Math.Abs(sides(0) - 30) > 0.02 OrElse Math.Abs(sides(1) - 80) > 0.02 OrElse Math.Abs(sides(2) - 30) > 0.02 Then
                Throw New Exception("Profiil peab olema 30/80/30, saadi " & String.Join("/", sides))
            End If
            If Math.Abs(result.PartLength - 200) > 0.001 OrElse result.Thickness <> 2 Then Throw New Exception("Pikkus 200 ja paksus 2, saadi " & result.PartLength & " / " & result.Thickness)
            If result.Marks.Count <> 2 OrElse result.Marks.Any(Function(m) m.Angle <> 90 OrElse m.Radius <> 2) OrElse result.Marks(0).Up <> result.Marks(1).Up Then
                Throw New Exception("Kaks 90° R2 painet samas suunas.")
            End If
            Dim blank = result.Blank
            If blank.Holes.Count <> 1 OrElse Math.Abs(blank.Holes(0).Diameter - 10) > 0.001 OrElse blank.Cutouts.Count <> 1 Then
                Throw New Exception("Üks Ø10 ava ja üks ovaalava, saadi " & blank.Describe())
            End If
            ' Ava seina keskel (y 40 = seina keskkoht), x 50 vasakust otsast.
            Dim hole = blank.Holes(0)
            Dim webMiddle = (result.Marks(0).Y1 + result.Marks(1).Y1) / 2
            If Math.Abs(hole.X - 50) > 0.05 OrElse Math.Abs(hole.Y - webMiddle) > 0.05 Then Throw New Exception("Ava peab olema x 50 seina keskel, saadi " & hole.X & ", " & hole.Y)
            Dim slotX = blank.Cutouts(0).Average(Function(sg) (sg.X1 + sg.X2) / 2)
            If Math.Abs(slotX - 150) > 0.5 Then Throw New Exception("Ovaal peab olema x 150, saadi " & slotX)
            If Math.Abs(blank.BoxLength - 200) > 0.01 AndAlso Math.Abs(blank.BoxWidth - 200) > 0.01 Then Throw New Exception("Laotuse pikkus 200, saadi " & blank.Describe())

            ' STEP-i tee: painutatud mudel ja töökoja laotus annavad tagasi joonise profiili.
            BendRules.Active = BendRules.LoadEmbedded()
            Dim stepFile = Path.Combine(folder, "u.step")
            BentSolidStep.Write(stepFile, "u", blank.Contour, blank.Holes, result.Marks, result.Thickness, Nothing, blank.Cutouts)
            Dim model = SheetMetalModel.Load(stepFile)
            Dim data = BystronicData.LoadEmbedded()
            Dim setup As New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "S355MC"), .Thickness = 2, .Machine = PressBrakeMachine.Xpert320Name,
                .Die = data.Dies.First(Function(d) d.Name = "V16-85"), .Punch = data.Punches.First(Function(p) p.Name = "P05SR-175")}
            Dim shop = StepBending.ShopPattern(model, setup)
            Dim bends = shop.Bends.Select(Function(b) New BpxBend With {.BendIndex = b.Index, .Angle = b.Angle, .Up = b.Up, .Deduction = b.Deduction}).ToList()
            Dim profile = BpxExport.ProfileFromPattern(shop.Pattern, bends)
            If Not profile.HasValue OrElse profile.Value.Sides.Length <> 3 OrElse Math.Abs(profile.Value.Sides(0) - 30) > 0.05 OrElse
                Math.Abs(profile.Value.Sides(1) - 80) > 0.05 OrElse Math.Abs(profile.Value.Sides(2) - 30) > 0.05 Then
                Throw New Exception("3D-mudeli profiil peab olema 30/80/30.")
            End If
            If shop.Pattern.Holes.Count <> 2 Then Throw New Exception("3D-mudeli laotuses peab olema 2 ava, saadi " & shop.Pattern.Holes.Count)

            ' Katkestatud eestvaade: pikkus 1200 mõõdust, parempoolne ovaal 50 mm paremast otsast.
            Dim broken = ProfileDrawing.Read(Drawing(True), facts)
            If broken Is Nothing OrElse Math.Abs(broken.PartLength - 1200) > 0.001 Then Throw New Exception("Katkestatud vaate pikkus 1200 mõõdust.")
            Dim brokenSlot = broken.Blank.Cutouts(0).Average(Function(sg) (sg.X1 + sg.X2) / 2)
            If Math.Abs(brokenSlot - 1150) > 0.5 OrElse Math.Abs(broken.Blank.Holes(0).X - 50) > 0.05 Then Throw New Exception("Katkestatud vaates ava x 50 ja ovaal x 1150, saadi " & broken.Blank.Holes(0).X & " / " & brokenSlot)
            If Not broken.Notes.Any(Function(n) n.Contains("katkestatud")) Then Throw New Exception("Katkestatud vaate märkus puudub.")

            ' Lõiketa joonis ei ole profiilijoonis.
            Dim plain As New DxfDocument()
            plain.Entities.Add(New Line(New Vector2(0, 0), New Vector2(100, 0)))
            If ProfileDrawing.Read(plain, facts) IsNot Nothing Then Throw New Exception("Ainult joon ei ole profiilijoonis.")

            Console.WriteLine("PASS: profiilijoonis (lõige + eestvaade): U 30/80/30 lõikest, pikkus mõõdust, ava ja ovaal seinas, 3D-mudeli laotus annab profiili tagasi, katkestatud vaade.")
        Finally
            BendRules.Active = savedRules
            Try
                Directory.Delete(folder, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub

    ''' <summary>U-profiil lõikes (sein x 300…302, ääred paremale) ja eestvaade vasakul (0…200 või katkestusega 0…90 | 110…200).</summary>
    Private Function Drawing(broken As Boolean) As DxfDocument
        Dim doc As New DxfDocument()
        ' Lõige: välisraadius 4, siseraadius 2.
        doc.Entities.Add(New Line(New Vector2(300, 4), New Vector2(300, 76)))
        doc.Entities.Add(New Line(New Vector2(302, 4), New Vector2(302, 76)))
        doc.Entities.Add(New Arc(New Vector2(304, 76), 4, 90, 180))
        doc.Entities.Add(New Arc(New Vector2(304, 76), 2, 90, 180))
        doc.Entities.Add(New Arc(New Vector2(304, 4), 4, 180, 270))
        doc.Entities.Add(New Arc(New Vector2(304, 4), 2, 180, 270))
        doc.Entities.Add(New Line(New Vector2(304, 80), New Vector2(330, 80)))
        doc.Entities.Add(New Line(New Vector2(304, 78), New Vector2(330, 78)))
        doc.Entities.Add(New Line(New Vector2(330, 78), New Vector2(330, 80)))
        doc.Entities.Add(New Line(New Vector2(304, 0), New Vector2(330, 0)))
        doc.Entities.Add(New Line(New Vector2(304, 2), New Vector2(330, 2)))
        doc.Entities.Add(New Line(New Vector2(330, 0), New Vector2(330, 2)))
        ' Eestvaade (seestpoolt): välisservad 0 ja 80, painde puutujajooned 2 ja 78.
        Dim spans = If(broken, {(0.0, 90.0), (110.0, 200.0)}, {(0.0, 200.0)})
        For Each span In spans
            For Each y In {0.0, 2.0, 78.0, 80.0}
                doc.Entities.Add(New Line(New Vector2(span.Item1, y), New Vector2(span.Item2, y)))
            Next
        Next
        doc.Entities.Add(New Line(New Vector2(0, 0), New Vector2(0, 80)))
        doc.Entities.Add(New Line(New Vector2(200, 0), New Vector2(200, 80)))
        doc.Entities.Add(New Circle(New Vector2(50, 40), 5))
        ' Ovaal 20 × 8 keskpunktiga (150, 30): kaks sirget ja kaks poolringi eraldi.
        doc.Entities.Add(New Line(New Vector2(144, 26), New Vector2(156, 26)))
        doc.Entities.Add(New Line(New Vector2(156, 34), New Vector2(144, 34)))
        doc.Entities.Add(New Arc(New Vector2(156, 30), 4, 270, 90))
        doc.Entities.Add(New Arc(New Vector2(144, 30), 4, 90, 270))
        ' Pikkuse mõõt vaate all.
        doc.Entities.Add(New Line(New Vector2(0, -15), New Vector2(200, -15)))
        doc.Entities.Add(New Text(If(broken, "1200", "200"), New Vector2(95, -13), 3.5))
        Return doc
    End Function
End Module
