Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.StepImport
Imports netDxf
Imports netDxf.Entities

''' <summary>Kinnipressitud tagasipööre (180°) STEP-is (sünteetiline): laotus ei tohi kukkuda nurgapiirangule (1…179°),
''' tagasipöörde mahaarvamine on 0,43·t või painutajate reegel "tagasipoore", tagasipööre ei lähe pingi kontrolli ega tööriistavalikusse.</summary>
Friend Module ClosedHemRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "ClosedHem-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Dim savedRules = BendRules.Active
        Try
            Const thickness As Double = 1.5
            Dim flat = Path.Combine(folder, "laotus.dxf")
            Dim doc As New DxfDocument(Header.DxfVersion.AutoCad2010)
            Dim corners = {New Vector2(0, 0), New Vector2(200, 0), New Vector2(200, 100), New Vector2(0, 100)}
            For i = 0 To 3
                doc.Entities.Add(New Line(corners(i), corners((i + 1) Mod 4)))
            Next
            doc.Save(flat)
            Dim blank = FlatBlank.Load(flat)
            Dim marks As New List(Of DrawingBendMark) From {
                New DrawingBendMark With {.X1 = 0, .Y1 = 15, .X2 = 200, .Y2 = 15, .Angle = 180, .Radius = 0, .Up = True},
                New DrawingBendMark With {.X1 = 0, .Y1 = 70, .X2 = 200, .Y2 = 70, .Angle = 90, .Radius = 1.5, .Up = True}}
            Dim stepFile = Path.Combine(folder, "tagasipoore.step")
            If BentSolidStep.Write(stepFile, "tagasipoore", blank.Contour, blank.Holes, marks, thickness) <= 0 Then Throw New Exception("Tagasipöördega tahkis peab tekkima.")
            Dim model = SheetMetalModel.Load(stepFile)
            If model.Bends.Count <> 2 OrElse Not model.Bends.Any(Function(b) ClosedHem.IsHem(b.Angle)) Then
                Throw New Exception("STEP-is peab olema 2 painet, üks neist 180°: " & String.Join(", ", model.Bends.Select(Function(b) b.Angle.ToString("0.#"))))
            End If

            Dim data = BystronicData.LoadEmbedded()
            Dim setup As New BendSetup With {.Material = data.Materials.First(Function(m) m.Name.Contains("DC01")), .Thickness = thickness, .Machine = PressBrakeMachine.Xpert320Name}
            Dim choice = BendAdvisor.RadiusChoices(data, setup.Material, thickness, 1.5, data.Dies.First(), data.Punches.First(), setup.Machine, False, 90, True).First()
            setup.Die = choice.Die : setup.Punch = choice.Punch

            BendRules.Active = BendRules.LoadEmbedded()
            Dim shop = StepBending.ShopPattern(model, setup)
            If Not shop.CanBend Then Throw New Exception("Tagasipööre ei tohi pingi kontrolli kukutada: " & String.Join(" | ", shop.Problems))
            Dim hem = shop.Bends.SingleOrDefault(Function(b) b.IsHem)
            If hem Is Nothing Then Throw New Exception("Tagasipööre peab olema paindetabelis märgitud.")
            If Math.Abs(hem.Deduction - ClosedHem.DefaultFactor * thickness) > 0.0001 Then Throw New Exception("Reeglita tagasipöörde mahaarvamine on 0,43·t, saadi " & hem.Deduction.ToString())
            If Not Double.IsNaN(hem.RequiredTons) Then Throw New Exception("Tagasipöörde jõudu ei arvutata õhkpainutuse valemiga.")
            If shop.MachineCheckComplete Then Throw New Exception("Tagasipöördega detaili pingi kontroll on osaline.")
            Dim across = Math.Min(shop.Pattern.Width, shop.Pattern.Height)

            ' Painutajate reegel asendab rusikareegli ja muudab laotust täpselt vahe võrra.
            BendRules.Active = BendRules.Merge(BendRules.LoadEmbedded(), BendRules.Parse("tagasipoore;DC01;1.5;;;;1.0;;;proovitükk"), "test")
            Dim measured = StepBending.ShopPattern(model, setup)
            Dim hemMeasured = measured.Bends.Single(Function(b) b.IsHem)
            If Math.Abs(hemMeasured.Deduction - 1.0) > 0.0001 Then Throw New Exception("Reegel tagasipoore peab andma mahaarvamise 1,0 mm, saadi " & hemMeasured.Deduction.ToString())
            Dim acrossMeasured = Math.Min(measured.Pattern.Width, measured.Pattern.Height)
            Dim expected = across - (1.0 - ClosedHem.DefaultFactor * thickness)
            If Math.Abs(acrossMeasured - expected) > 0.01 Then
                Throw New Exception("Laotus peab muutuma mahaarvamiste vahe võrra: " & acrossMeasured.ToString("0.###") & " / " & expected.ToString("0.###"))
            End If
            If BendRules.Parse("tagasipoore;DC01;;;;;1.0;;;").Problems.Count = 0 Then Throw New Exception("Paksuseta tagasipöörde reegel on viga.")
            Console.WriteLine("PASS: kinnipressitud tagasipööre STEP-is: laotus, 0,43·t või painutajate reegel, pingi kontroll osaline.")
        Finally
            BendRules.Active = savedRules
            Directory.Delete(folder, True)
        End Try
    End Sub
End Module
