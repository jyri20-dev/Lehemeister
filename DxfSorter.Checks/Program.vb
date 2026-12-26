Imports System.IO
Imports System.Globalization
Module Program
    Sub Main(args As String())
        If args.Length = 1 AndAlso args(0) = "--joonestus" Then
            ' Ainult Joonestuse 2D geomeetria (1.37.0): kiire kontroll käskude muutmisel.
            TubeRegression.Run()
            GeoDrawingRegression.Run()
            DraftRegression.Run()
            SheetPartRegression.Run()
            SheetSortRegression.Run()
            Return
        End If
        If args.Length = 2 AndAlso args(0) = "--step-sample-plate" Then
            ' Sünteetiline kaldservaga plaat (üldine STEP-lahtilaotus) akna suitsutesti jaoks.
            StepRegression.WritePlateSample(args(1))
            Console.WriteLine("PASS: STEP-plaadi näidis kirjutatud: " & args(1))
            Return
        End If
        If args.Length = 2 AndAlso args(0) = "--step-sample" Then
            ' Sünteetiline STEP Painde kontrolli akna suitsutesti jaoks.
            StepRegression.WriteSample(args(1))
            ' Sama nimega joonise PDF materjaliga: aken peab materjali selle järgi valima.
            GeometrySourceRegression.WriteTextPdf(Path.ChangeExtension(args(1), ".pdf"), "Materjal: AISI 304  t=2")
            Console.WriteLine("PASS: STEP-näidis kirjutatud: " & args(1))
            Return
        End If
        If args.Length = 2 AndAlso args(0) = "--bend-pdf-samples" Then
            GeometrySourceRegression.WriteBendPdfSamples(args(1))
            Return
        End If
        If args.Length = 2 AndAlso args(0) = "--bysoft-report" Then
            ' BySofti painded vs programm rea kaupa (anonüümne CSV analüüsi jaoks).
            BySoftDeductionRegression.WriteReport(args(1))
            Console.WriteLine("PASS: BySofti võrdlus kirjutatud: " & args(1))
            Return
        End If
        If args.Length >= 1 AndAlso args.Length <= 3 AndAlso args(0) = "--kinnituste-lahknevused" Then
            ' Kinnitatud.csv (vaikimisi %LOCALAPPDATA%\DxfSorter\Painutus) vs tabel: seadistused, kus vahe on üle 0,3 mm painde kohta; valikuliselt CSV.
            VerifiedDiscrepancyRegression.PrintLocal(If(args.Length > 1, args(1), Nothing), If(args.Length > 2, args(2), Nothing))
            Return
        End If
        If (args.Length = 3 OrElse args.Length = 4) AndAlso args(0) = "--batch" Then
            ' Testirežiim ilma aknata (1.13.30): PDF/DXF/DWG kaust → JSON-read (FileBatch). Valikuline 4. argument = max failide arv.
            FileBatch.Run(args(1), args(2), If(args.Length = 4, Integer.Parse(args(3), CultureInfo.InvariantCulture), Integer.MaxValue))
            Return
        End If
        If args.Length = 3 AndAlso args(0) = "--clean-folder" Then
            CleaningBatch.Run(args(1), args(2))
            Return
        End If
        If args.Length = 1 AndAlso args(0) = "--pdf-checks" Then
            PdfReadingRegression.Run()
            Return
        End If
        If args.Length = 2 AndAlso args(0) = "--title-block-samples" Then
            ' 1.28.1: nurgatempli paksuse ja mitme mõõtkavaga näidisjoonised (PDF + DXF) akna käsitsi proovimiseks.
            PdfReadingRegression.WriteTitleBlockSamples(args(1))
            Console.WriteLine("PASS: nurgatempli näidised kirjutatud: " & args(1))
            Return
        End If
        If args.Length = 1 AndAlso args(0) = "--chat-checks" Then
            ChatBoardRegression.Run()
            Return
        End If
        If args.Length = 1 AndAlso args(0) = "--laser-checks" Then
            LaserPrepRegression.Run()
            Return
        End If
        If args.Length = 1 AndAlso args(0) = "--bysoft-checks" Then
            BySoftDeductionRegression.Run()
            Return
        End If
        If args.Length = 1 AndAlso args(0) = "--log-checks" Then
            DiagnosticLogRegression.Run()
            DiagnosticReportRegression.Run()
            PreparedFolderRegression.Run()
            Return
        End If
        If args.Length = 1 AndAlso args(0) = "--preparation-checks" Then
            PreparationRegression.Run()
            NativePreparationRegression.Run()
            NormalizationRegression.Run()
            NativeDwgRegression.Run()
            DrawingRouteRegression.Run()
            SidecarRegression.Run()
            Return
        End If
        If args.Length = 3 AndAlso args(0) = "--native-prepare" Then
            If Not DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(args(1), args(2)) Then Throw New Exception("Joonis vajab üldist ettevalmistust (DxfNormalization).")
            Console.WriteLine("PASS: täpne ettevalmistus ilma välise mootorita.")
            Return
        End If
        If args.Length > 0 AndAlso args(0) = "--clean-checks" Then
            CleaningRegression.Run()
            DwgCleaningRegression.Run()
            TeklaSheetRegression.Run()
            DrawingSceneRegression.Run()
            ViewerStage2Regression.Run()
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
        TubeRegression.Run()
        GeoDrawingRegression.Run()
        SharedReleaseRegression.Run()
        ' 1.28.1: vestluste ühine loogika (Windowsi aken ja veeb).
        ChatBoardRegression.Run()
        LaserPrepRegression.Run()
        LaserTableRegression.Run()
        LaserReadyRegression.Run()
        LaserCurveRegression.Run()
        LaserSafetyRegression.Run()
        DrawingSceneRegression.Run()
        ViewerStage2Regression.Run()
        DimensionRegression.Run()
        ToolInventoryRegression.Run()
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
        NormalizationRegression.Run()
        BendRegression.Run()
        BendRegression.Run()
        BySoftDeductionRegression.Run()
        DatabaseHistoryRegression.Run()
        VerifiedDiscrepancyRegression.Run()
        FlatDxfProfileRegression.Run()
        FlatBlankRegression.Run()
        FlatHoleCheckRegression.Run()
        DrawingMaterialRegression.Run()
        BendSimulationRegression.Run()
        BendSimulationRegression.Run()
        StepRegression.Run()
        DrawingSheetTrayRegression.Run()
        PdfFlatViewRegression.Run()
        PdfLayeredFlatRegression.Run()
        BpxExportRegression.Run()
        ProfileDrawingRegression.Run()
        ViewsDrawingRegression.Run()
        PlainBendLineRegression.Run()
        ' 1.22.0: Joonestuse lahtilaotus (nurga leevendused, paindejoonte kiht, tagasilugemine).
        FlatSketchRegression.Run()
        DraftRegression.Run()
        SheetPartRegression.Run()
        SheetSortRegression.Run()
        ' 1.24.0: STEP-mudeli painutamine 3D-s sammhaaval (mitmes suunas painutatud detaili simulatsioon).
        SolidFoldRegression.Run()
        BendLineEndRegression.Run()
        ClosedHemRegression.Run()
        PdfReadingRegression.Run()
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
