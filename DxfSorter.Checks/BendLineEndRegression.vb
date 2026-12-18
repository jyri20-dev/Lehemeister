Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

''' <summary>Paindejoon, mis lõpeb joonisel täpselt kontuuril (pilu serv), ei pikene üle pilu taga oleva painutamata osa
''' (kasutaja 18.12.2026: ainult PDF-ist laotus andis "Kontuuri silmus jäi lahti"). Joonisel kontuurist lühem joon pikeneb endiselt
''' kõige kaugemate lõikepunktideni. Sünteetiline; kliendi joonist repos ei ole.</summary>
Friend Module BendLineEndRegression
    Public Sub Run()
        ' Äärik vasakul üleval (x 0..75, y 82..162), plaat paremal (x 59..122, y 0..162), nende vahel 1 mm pilu (y 81..82, x 59..75).
        Dim pts = {(0.0, 82.0), (75.0, 82.0), (75.0, 81.0), (59.0, 81.0), (59.0, 0.0), (122.0, 0.0), (122.0, 162.0), (0.0, 162.0)}
        Dim contour As New List(Of DrawSegment)
        For i = 0 To pts.Length - 1
            Dim a = pts(i), b = pts((i + 1) Mod pts.Length)
            contour.Add(DrawSegment.Line(a.Item1, a.Item2, b.Item1, b.Item2))
        Next

        Dim drawn As New DrawingBendMark With {.Angle = 90, .Up = True, .Radius = 8, .X1 = 65.4, .Y1 = 161.97, .X2 = 65.4, .Y2 = 81.98, .Length = 79.99}
        If Not DrawingBendCheck.ClipToContour(drawn, contour) Then Throw New Exception("Paindejoon peab kontuuriga lõikuma.")
        If Math.Abs(drawn.Y1 - 162) > 0.001 OrElse Math.Abs(drawn.Y2 - 82) > 0.001 OrElse Math.Abs(drawn.Length - 80) > 0.001 Then
            Throw New Exception("Pilu serval lõppev paindejoon peab jääma 162 → 82, saadi " & drawn.Y1 & " → " & drawn.Y2)
        End If

        Dim shorter As New DrawingBendMark With {.Angle = 90, .Up = True, .Radius = 8, .X1 = 65.4, .Y1 = 150, .X2 = 65.4, .Y2 = 100, .Length = 50}
        DrawingBendCheck.ClipToContour(shorter, contour)
        If Math.Abs(shorter.Y1 - 162) > 0.001 OrElse Math.Abs(shorter.Y2) > 0.001 Then
            Throw New Exception("Kontuurist lühem paindejoon pikeneb kaugeimate lõikepunktideni (162 → 0), saadi " & shorter.Y1 & " → " & shorter.Y2)
        End If

        Dim own As New DrawingBendMark With {.Angle = 90, .Up = True, .Radius = 8, .X1 = 65.4, .Y1 = 150, .X2 = 65.4, .Y2 = 100, .Length = 50}
        DrawingBendCheck.ClipToContour(own, contour, ownStretch:=True)
        If Math.Abs(own.Y1 - 162) > 0.001 OrElse Math.Abs(own.Y2 - 82) > 0.001 Then Throw New Exception("ownStretch: joone enda lõik 162 → 82, saadi " & own.Y1 & " → " & own.Y2)

        Dim folder = Path.Combine(Path.GetTempPath(), "BendEnd-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Dim savedRules = BendRules.Active
        Try
            Dim stepFile = Path.Combine(folder, "pilu.step")
            Dim report As New BentSolidReport With {.SimplifyCorners = True}
            If BentSolidStep.Write(stepFile, "pilu", contour, New List(Of FlatBlank.Hole)(), {drawn}, 8, report, Nothing) <= 0 Then
                Throw New Exception("Piluga detaili painutatud tahkis peab tekkima.")
            End If
            Dim model = SheetMetalModel.Load(stepFile)
            model.Corners = report
            If model.Bends.Count <> 1 Then Throw New Exception("Piluga detailil on üks paine, saadi " & model.Bends.Count)
            Dim data = BystronicData.LoadEmbedded()
            BendRules.Active = BendRules.LoadEmbedded()
            Dim setup As New BendSetup With {.Material = data.Material("1.4301"), .Thickness = 8, .Machine = PressBrakeMachine.Xpert320Name,
                .Die = data.Dies.First(Function(d) d.Name.Trim() = "V50-60"), .Punch = data.Punches.First(Function(p) p.Name = "P07R-175")}
            Dim shop = StepBending.ShopPattern(model, setup)
            If shop.Bends.Count <> 1 OrElse shop.CornersMissing Then Throw New Exception("Töökoja laotus: üks paine ja nurgad paigas.")
            Dim deduction = shop.Bends(0).Deduction
            ' Joonise laotus on 122 lai; töökoja oma erineb ainult mahaarvamise võrra (mudeli paine R8, sisemõõt jääb samaks).
            If Math.Abs(shop.Pattern.Height - 162) > 0.05 AndAlso Math.Abs(shop.Pattern.Width - 162) > 0.05 Then
                Throw New Exception("Töökoja laotuse pikkus piki painet peab jääma 162, saadi " & shop.Pattern.Width & " × " & shop.Pattern.Height)
            End If
            If Not (deduction > 10 AndAlso deduction < 20) Then Throw New Exception("1.4301 t8 V50 mahaarvamine tabelist, saadi " & deduction)
        Finally
            BendRules.Active = savedRules
            Try
                Directory.Delete(folder, True)
            Catch
            End Try
        End Try
        Console.WriteLine("PASS: pilu serval lõppev paindejoon ei pikene üle painutamata osa (3D ja töökoja laotus tekivad); lühem joon pikeneb kontuurini.")
    End Sub
End Module
