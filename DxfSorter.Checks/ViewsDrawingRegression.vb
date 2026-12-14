Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.StepImport
Imports netDxf
Imports netDxf.Entities

''' <summary>Painutatud detaili joonis vaadetega, lahtilaotust joonisel ei ole (kasutaja soov 14.12.2026): sünteetiline U-kronstein
''' 30/80/30, t 2, R2, laius 40. Eestvaade = profiil, all pealtvaade (2 × Ø9 seinas), paremal külgvaade (ääriku otsas R10 nurgad,
''' Ø6 „THRU ALL“). Painutuse joonislehe lugeja teeb vaadetest lahtilaotuse (K-teguriga), STEP-i tee annab profiili tagasi.</summary>
Friend Module ViewsDrawingRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "ViewsDrawing-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Dim savedRules = BendRules.Active
        Try
            Dim sample = Path.Combine(folder, "kronstein.dxf")
            Drawing().Save(sample)
            Dim sheet = DrawingSheetBends.Read(sample)
            If Not sheet.Derived OrElse sheet.Blank Is Nothing Then Throw New Exception("Vaadetest lahtilaotust ei tehtud: " & String.Join(" / ", sheet.Notes))
            If sheet.Marks.Count <> 2 OrElse sheet.Marks.Any(Function(m) m.Angle <> 90 OrElse m.Radius <> 2) OrElse sheet.Marks(0).Up <> sheet.Marks(1).Up Then
                Throw New Exception("Kaks 90° R2 painet samas suunas, saadi " & sheet.Marks.Count)
            End If
            If Math.Abs(sheet.Facts.Thickness - 2) > 0.001 Then Throw New Exception("Paksus 2 profiilist, saadi " & sheet.Facts.Thickness)
            Dim blank = sheet.Blank
            Dim zone = Math.PI / 2 * (2 + BentSolidStep.KFactor * 2)
            Dim total = 26 + 72 + 26 + 2 * zone
            If Math.Abs(blank.BoxLength - total) > 0.01 OrElse Math.Abs(blank.BoxWidth - 40) > 0.01 Then Throw New Exception("Laotus " & total.ToString("0.##") & " × 40, saadi " & blank.Describe())
            If blank.Contour.Where(Function(sg) sg.IsArc AndAlso Math.Abs(sg.R - 10) < 0.001).Count() <> 4 Then Throw New Exception("Äärikute otstes 4 × R10 nurka (külgvaatest).")
            Dim near = Function(h As FlatBlank.Hole, x As Double, y As Double, d As Double) Math.Abs(h.X - x) < 0.01 AndAlso Math.Abs(h.Y - y) < 0.01 AndAlso Math.Abs(h.Diameter - d) < 0.001
            Dim expected = {(15.0, 12.0, 6.0), (15.0, total - 12, 6.0), (25.0, 26 + zone + 16, 9.0), (25.0, 26 + zone + 56, 9.0)}
            If blank.Holes.Count <> 4 OrElse Not expected.All(Function(e) blank.Holes.Any(Function(h) near(h, e.Item1, e.Item2, e.Item3))) Then
                Throw New Exception("Avad: Ø6 mõlemas äärikus (THRU ALL) 12 mm otsast, 2 × Ø9 seinas; saadi " &
                                    String.Join("; ", blank.Holes.Select(Function(h) h.X.ToString("0.##") & "," & h.Y.ToString("0.##") & " Ø" & h.Diameter.ToString("0.##"))))
            End If

            ' STEP-i tee nagu Painutuses: painutatud mudel ja töökoja laotus annavad tagasi joonise profiili ja kõik avad.
            BendRules.Active = BendRules.LoadEmbedded()
            Dim stepFile = Path.Combine(folder, "kronstein.step")
            BentSolidStep.Write(stepFile, "kronstein", blank.Contour, blank.Holes, sheet.Marks, 2, Nothing, blank.Cutouts)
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
            If shop.Pattern.Holes.Count <> 4 Then Throw New Exception("3D-mudeli laotuses peab olema 4 ava, saadi " & shop.Pattern.Holes.Count)
            Console.WriteLine("PASS: painutatud detaili vaated (lahtilaotust joonisel ei ole): U 30/80/30 eestvaatest, laius ja seina avad pealtvaatest, otste R10 ja THRU ALL ava külgvaatest, STEP-i tee annab profiili tagasi.")
        Finally
            BendRules.Active = savedRules
            Try
                Directory.Delete(folder, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub

    Private Function Drawing() As DxfDocument
        Dim document As New DxfDocument()
        Dim line = Sub(x1 As Double, y1 As Double, x2 As Double, y2 As Double) document.Entities.Add(New Line(New Vector2(x1, y1), New Vector2(x2, y2)))
        Dim arc = Sub(cx As Double, cy As Double, r As Double, a0 As Double, a1 As Double) document.Entities.Add(New Arc(New Vector2(cx, cy), r, a0, a1))
        ' Eestvaade: ∩ 80 × 30, t 2, siseraadius 2 (välis 4).
        line(0, 0, 0, 26) : arc(4, 26, 4, 90, 180) : line(4, 30, 76, 30) : arc(76, 26, 4, 0, 90) : line(80, 26, 80, 0)
        line(2, 0, 2, 26) : arc(4, 26, 2, 90, 180) : line(4, 28, 76, 28) : arc(76, 26, 2, 0, 90) : line(78, 26, 78, 0)
        line(0, 0, 2, 0) : line(78, 0, 80, 0)
        ' Pealtvaade all (ISO E): 80 × 40, painde puutejooned, seinas 2 × Ø9 25 mm profiilipoolsest servast.
        line(0, -80, 80, -80) : line(80, -80, 80, -40) : line(80, -40, 0, -40) : line(0, -40, 0, -80)
        line(4, -80, 4, -40) : line(76, -80, 76, -40)
        document.Entities.Add(New Circle(New Vector2(20, -65), 4.5))
        document.Entities.Add(New Circle(New Vector2(60, -65), 4.5))
        ' Külgvaade paremal: 40 × 30, ääriku otsas R10 nurgad, Ø6 12 mm otsast, 15 mm profiilipoolsest servast.
        line(130, 0, 150, 0) : arc(130, 10, 10, 180, 270) : arc(150, 10, 10, 270, 360)
        line(120, 10, 120, 30) : line(160, 10, 160, 30) : line(120, 30, 160, 30)
        line(120, 28, 160, 28) : line(120, 26, 160, 26)
        document.Entities.Add(New Circle(New Vector2(135, 12), 3))
        document.Entities.Add(New Text("Ø6 THRU ALL", New Vector2(170, 12), 2.5))
        document.Entities.Add(New Text("S355J2", New Vector2(0, -100), 2.5))
        Return document
    End Function
End Module
