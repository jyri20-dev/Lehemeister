Imports System.IO
Imports System.Globalization
Module Program
    Sub Main(args As String())
        If args.Length = 1 AndAlso args(0) = "--log-checks" Then
            DiagnosticLogRegression.Run()
            DiagnosticReportRegression.Run()
            PreparedFolderRegression.Run()
            Return
        End If
        If args.Length = 2 AndAlso args(0) = "--prep-checks" Then
            PrepLibraryRegression.Run(args(1))
            Return
        End If
        If args.Length = 3 AndAlso args(0) = "--cutpart-checks" Then
            CutPartChecks.Run(args(1), args(2))
            Return
        End If
        If args.Length = 2 AndAlso args(0) = "--prep-missing-library" Then
            PrepMissingLibraryCheck.Run(args(1))
            Return
        End If
        If args.Length = 3 AndAlso args(0) = "--native-prepare" Then
            If Not DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(args(1), args(2)) Then Throw New Exception("Joonis vajab üldist mootoriga ettevalmistust.")
            Console.WriteLine("PASS: täpne ettevalmistus ilma välise mootorita.")
            Return
        End If
        If args.Length = 2 AndAlso args(0) = "--cad-import-checks" Then
            PreparationRegression.Run()
            EngineLocatorRegression.Run()
            NativePreparationRegression.Run()
            NativeDwgRegression.Run()
            DrawingRouteRegression.Run()
            Dim imported = Directory.GetFiles(args(1), "*.dxf")
            If imported.Length <> 2 Then Throw New InvalidDataException("PDF ja STEP testifailid peavad mõlemad olemas olema.")
            For Each filename In imported
                Dim document = netDxf.DxfDocument.Load(filename)
                If document Is Nothing OrElse document.Entities.All.Count() = 0 Then Throw New InvalidDataException("Imporditud DXF peab olema loetav.")
                Dim repair = DxfSorter.ContourRepair.Analyze(filename, New DxfSorter.RepairOptions())
                If repair.UnsupportedEntities <> 0 OrElse repair.OpenEndpointsBefore <> 0 OrElse repair.BranchEndpoints <> 0 Then Throw New InvalidDataException("Impordi kontuurid peavad säilima suletud ja parandajas toetatud.")
                Dim clean = DxfSorter.DrawingCleaner.Analyze(filename, New DxfSorter.CleaningOptions())
                If clean.KeptCount <> document.Entities.All.Count() OrElse clean.RemovedCount <> 0 Then Throw New InvalidDataException("Puhastaja ei tohi imporditud lõikekontuure kaotada.")
            Next
            Console.WriteLine("PASS: PDF/STEP imporditud DXF-id loetavad, suletud ja puhastamisel säilivad.")
            Return
        End If
        If args.Length > 0 AndAlso args(0) = "--repair-checks" Then
            If args.Length <> 3 Then Throw New ArgumentException("--repair-checks sisend.dxf väljund.dxf")
            RepairRegression.Run()
            Dim plan = DxfSorter.ContourRepair.Analyze(args(1), New DxfSorter.RepairOptions())
            plan.Export(args(2))
            If plan.OriginalEntityCount <> 454 OrElse plan.Bridges.Count <> 7 OrElse plan.OpenEndpointsAfter <> 0 OrElse plan.UnsupportedEntities <> 0 OrElse plan.BranchEndpoints <> 0 Then Throw New InvalidDataException("Tegeliku parandaja näidise tulemused ei klapi.")
            Console.WriteLine($"PASS: {plan.OriginalEntityCount} algobjekti säilivad; {plan.Bridges.Count} ühendust; lahtisi otsi {plan.OpenEndpointsBefore} -> {plan.OpenEndpointsAfter}; suurim vahe {plan.Bridges.Max(Function(b) b.Length):R}.")
            Return
        End If
        If args.Length > 0 AndAlso args(0) = "--clean-checks" Then
            CleaningRegression.Run()
            DwgCleaningRegression.Run()
            If args.Length <> 3 Then Throw New ArgumentException("--clean-checks sisend.dxf väljund.dxf")
            Dim plan = DxfSorter.DrawingCleaner.Analyze(args(1), New DxfSorter.CleaningOptions())
            plan.Export(args(2))
            Console.WriteLine($"PASS: puhastatud {plan.OriginalCount} -> {plan.KeptCount} objekti; tekstid {plan.Removed("Tekst")}, mõõdud {plan.Removed("Mõõdud")}, duplikaadid {plan.Removed("Duplikaadid")}.")
            Return
        End If
        If args.Length = 3 Then
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(args(2))
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(args(2))
        End If
        Console.WriteLine("Culture: " & CultureInfo.CurrentCulture.Name)
        Regression.Run()
        PositionRegression.Run()
        InputRegression.Run()
        CadInputRegression.Run()
        StructureRegression.Run()
        PerformanceRegression.Run()
        PartRulesRegression.Run()
        G3Regression.Run()
        UnlabelledRegression.Run()
        GeometrySourceRegression.Run()
        If args.Length < 2 OrElse args.Length > 3 Then Throw New ArgumentException("Kasutus: DxfSorter.Checks sisend.dxf väljundkaust")
        Dim drawing As New DxfSorter.Drawing(args(0))
        For Each p In drawing.Parts
            Console.WriteLine($"{p.Name};{p.Quantity};{p.Thickness};{p.EntityCount};{p.Status}")
        Next
        For Each warning In drawing.Warnings : Console.WriteLine(warning) : Next
        If drawing.Parts.Any(Function(p) p.Status <> "Valmis") Then Throw New Exception("Kõik näidise detailid peavad olema tuvastatud.")
        If DxfSorter.DxfPreparation.NeedsPreparationForExtraction(args(0)) Then Throw New Exception("Eraldaja loeb näidise otse; ettevalmistuse aken ei tohi avaneda.")
        Dim files = drawing.Export(args(1), "EM2746_")
        For Each exportedPath In files
            Dim reopened = netDxf.DxfDocument.Load(exportedPath)
            If reopened Is Nothing Then Throw New Exception("CAD-lugeja ei ava väljundit: " & exportedPath)
            Dim partIndex = files.IndexOf(exportedPath)
            If reopened.Entities.All.Count() <> drawing.Parts(partIndex).EntityCount Then Throw New Exception("Taasavatud geomeetria arv ei klapi")
        Next
        Dim noPrefixFiles = drawing.Export(args(1) & "-no-prefix", "", includeQuantity:=False)
        Dim labelFiles = drawing.Export(args(1) & "-with-labels", "EM2746_", True)
        For i = 0 To drawing.Parts.Count - 1
            Dim name = Path.GetFileNameWithoutExtension(noPrefixFiles(i))
            If name <> drawing.Parts(i).Name AndAlso Not name.StartsWith(drawing.Parts(i).Name & "_joonis", StringComparison.Ordinal) Then Throw New Exception("Tühja eesliite nimetus on vale")
            Dim reopened = netDxf.DxfDocument.Load(labelFiles(i))
            If reopened Is Nothing OrElse reopened.Entities.All.Count() <> drawing.Parts(i).EntityCount + 1 Then Throw New Exception("Infotekstiga väljund ei avane õigesti")
        Next
        Console.WriteLine("PASS: kõik väljundid taasavati netDxf CAD-lugejaga; ka tühi eesliide ja infotekstiga eksport.")
        If files.Count <> drawing.Parts.Count Then Throw New Exception("Failide arv ei ühti detailide arvuga.")
        Try
            drawing.Export(args(1), "EM2746_")
            Throw New Exception("Ülekirjutamise kaitse puudub.")
        Catch ex As IOException
            Console.WriteLine("Ülekirjutamise kaitse: OK")
        End Try
        If DxfSorter.Drawing.PlainText("PART_NAME={\fArial|b0;5131+}B") <> "PART_NAME=5131+B" Then Throw New Exception("MTEXT puhastus ebaõnnestus")
        Console.WriteLine($"PASS: {files.Count} detaili eksporditud.")
    End Sub
End Module
