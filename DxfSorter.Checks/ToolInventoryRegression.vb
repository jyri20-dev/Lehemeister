Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

Friend Module ToolInventoryRegression
    Public Sub Run()
        Dim stock = ToolInventory.BuiltIn, machine = PressBrakeMachine.Xpert320Name
        Expect(stock.InvalidRows.Count = 0, "manustatud tabel peab korrektselt avanema")
        Dim fit = stock.Assess(machine, "tempel", "P12SR-110-R10", 1160)
        Expect(fit.Problem Is Nothing AndAlso fit.Note Is Nothing AndAlso fit.Pieces.SequenceEqual({1030.0, 1030.0}), "vali vajalik arv tegelikke tükke")
        Dim undersized = stock.Assess(machine, "matriits", "V32-30", 1160)
        Expect(undersized.StockLength = 1030 AndAlso undersized.Problem IsNot Nothing, "kinnitatud tööpikkuse puudujääk")
        Dim cut = stock.Assess(machine, "matriits", "V06S-30", 330)
        Expect(cut.Problem Is Nothing AndAlso cut.Note IsNot Nothing AndAlso cut.Pieces.Length = 0, "lõigatud komplektist ei tuletata tükipikkust")
        Dim uncertain = stock.Assess(machine, "tempel", "P05R-155", 3800)
        Expect(uncertain.Problem Is Nothing AndAlso uncertain.Note IsNot Nothing, "vastuoluline pikkus jääb lahtiseks")
        Expect(stock.Assess(PressBrakeMachine.Xpert150Name, "matriits", "V32-30", 1160).Problem Is Nothing AndAlso
               stock.Assess(machine, "matriits", "V32-30 H105", 1160).StockLength = 0, "teise pingi või kõrguse varu ei oletata")
        Dim data = BystronicData.LoadEmbedded()
        Dim setup As New BendSetup With {.Machine = machine, .Inventory = stock, .Material = data.Material("AW5754"), .Thickness = 2,
            .Die = data.Dies.First(Function(tool) tool.Name.Trim() = "V32-30"),
            .Punch = data.Punches.First(Function(tool) tool.Name.Trim() = "P12SR-110-R10")}
        Dim profile = BendCalculator.Calculate(New Double() {100, 100}, DimensionMode.Outer, setup)
        Dim verdict = BendCalculator.CheckMachine(profile, setup, 900, 1160)
        Expect(Not verdict.CanBend AndAlso verdict.Problems.Any(Function(problem) problem.Contains("1030")), "katkematu töökate arvestab paindeulatust, mitte materjali osade summat")
        Dim plan = BpxExport.ProfilePattern(profile, 120).Pattern
        Dim line = plan.BendLines(0)
        line.X1 = 21 : line.X2 = 21
        Expect(FlatEdgeCheck.ForPattern(plan, setup).Any(Function(note) note.Contains("Küsi operaatorilt üle")), "lühikese ääre operaatori teade")
        line.X1 = 47 : line.X2 = 47
        Expect(FlatEdgeCheck.ForPattern(plan, setup).Count = 0, "piisava ääre korral hoiatust ei ole")
        Dim folder = Directory.CreateTempSubdirectory("tool-inventory-")
        Try
            File.WriteAllText(Path.Combine(folder.FullName, ToolInventory.FileName), "Xpert 320;matriits;V32-30;300*2+450;0;J;test")
            Dim custom = ToolInventory.LoadDefault(folder.FullName).Assess(machine, "matriits", "V32-30", 700)
            Expect(custom.Pieces.SequenceEqual({450.0, 300.0}), "kohalik tarkvaraseade asendab valitud tööriista rea")
        Finally
            folder.Delete(True)
        End Try
        Console.WriteLine("PASS: tööriistade varu — töökate, sektsioonid, pingi ja mudeli täpne vaste, ning paindejoone kaugus servast.")
    End Sub

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New InvalidOperationException("Tööriistade varu: " & message)
    End Sub
End Module
