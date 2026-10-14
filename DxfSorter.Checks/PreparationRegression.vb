Imports System.IO
Friend Module PreparationRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "CadPreparation-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim filename = Path.Combine(folder, "test.dxf")
            For Each kind In {"INSERT", "SPLINE", "ELLIPSE", "POLYLINE", "POINT", "HATCH"}
                WriteFixture(filename, "0", kind)
                If Not DxfSorter.DxfPreparation.NeedsNormalization(filename) OrElse Not DxfSorter.DxfPreparation.NeedsPreparationForExtraction(filename) Then Throw New Exception("Ettevalmistus peab tuvastama " & kind)
            Next
            ' Mõõdud ja viited ei ole lõikegeomeetria: ainult nende pärast CAD-ettevalmistust ei avata (see lõhuks mõõtjooned LINE-ideks).
            For Each kind In {"DIMENSION", "ARC_DIMENSION", "LEADER", "MULTILEADER", "TOLERANCE"}
                WriteFixture(filename, "0", kind, "8", "MOOT", "10", "500", "20", "500")
                If DxfSorter.DxfPreparation.NeedsNormalization(filename) OrElse DxfSorter.DxfPreparation.NeedsPreparationForExtraction(filename) Then Throw New Exception(kind & " üksi ei tohi avada CAD-ettevalmistust.")
            Next
            WriteFixture(filename, "0", "INSERT", "2", "*D12", "10", "0", "20", "0")
            If DxfSorter.DxfPreparation.NeedsNormalization(filename) Then Throw New Exception("Mõõdu anonüümse ploki (*D) viide üksi ei tohi avada CAD-ettevalmistust.")
            WriteFixture(filename, "0", "DIMENSION", "8", "MOOT", "0", "SPLINE", "8", "CUT")
            If Not DxfSorter.DxfPreparation.NeedsNormalization(filename) Then Throw New Exception("SPLINE avab ettevalmistuse ka mõõdu kõrval.")
            ' Kontuuride parandaja jätab sama mõõtude perekonna vahele (ettevalmistust enam ei avata, seega peab ta need ise taluma).
            WriteFixture(filename, "0", "LINE", "10", "0", "20", "0", "11", "50", "21", "0", "0", "LINE", "10", "50", "20", "0", "11", "50", "21", "30", "0", "LINE", "10", "50", "20", "30", "11", "0", "21", "30", "0", "LINE", "10", "0", "20", "30", "11", "0", "21", "0",
                         "0", "ARC_DIMENSION", "8", "MOOT", "0", "LARGE_RADIAL_DIMENSION", "8", "MOOT", "0", "TOLERANCE", "8", "MOOT", "0", "INSERT", "8", "MOOT", "2", "*D7", "10", "0", "20", "0")
            Dim repair = DxfSorter.ContourRepair.Analyze(filename, New DxfSorter.RepairOptions())
            If repair.UnsupportedEntities <> 0 OrElse repair.OpenEndpointsBefore <> 0 Then Throw New Exception("Parandaja peab mõõdud ja *D viited vahele jätma, toetamata objekte " & repair.UnsupportedEntities.ToString())
            WriteFixture(filename, "0", "MTEXT", "1", "QUANTITY=1\PPART_NAME=A\PTHICKNESS=5", "0", "SPLINE", "8", "CUT")
            If Not DxfSorter.DxfPreparation.NeedsPreparationForExtraction(filename) Then Throw New Exception("PART_NAME-joonise SPLINE vajab ettevalmistust.")
            WriteFixture(filename, "0", "MTEXT", "42", "25", "1", "PART_NAME=A")
            If DxfSorter.DxfPreparation.NeedsNormalization(filename) Then Throw New Exception("MTEXT-i laius ei ole kaarega kontuur.")
            WriteFixture(filename, "0", "CIRCLE", "5", "AB", "8", "CUT", "230", "-1")
            Using report = System.Text.Json.JsonDocument.Parse(DxfSorter.DxfPreparation.Describe(filename))
                If report.RootElement.GetProperty("objects").GetProperty("CIRCLE").GetInt32() <> 1 OrElse Not report.RootElement.GetProperty("problems")(0).GetString().Contains("kiht=CUT | tunnus=AB") Then Throw New Exception("Diagnostika peab näitama probleemse objekti kihti ja tunnust.")
            End Using
            If Not DxfSorter.DxfPreparation.NeedsNormalization(filename) Then Throw New Exception("Pööratud tasandi suund peab avama ettevalmistuse.")
            WriteFixture(filename, "0", "LWPOLYLINE", "42", "0.5")
            If Not DxfSorter.DxfPreparation.NeedsNormalization(filename) Then Throw New Exception("Kaarega polüjoon peab avama ettevalmistuse.")
            WriteFixture(filename, "0", "VIEWPORT", "67", "1")
            If DxfSorter.DxfPreparation.NeedsNormalization(filename) Then Throw New Exception("Paberiruumi vaade ei vaja mudeliruumi ettevalmistust.")
            Using report = System.Text.Json.JsonDocument.Parse(DxfSorter.DxfPreparation.Describe(filename))
                If report.RootElement.GetProperty("problems").GetArrayLength() <> 0 Then Throw New Exception("Paberiruumi vaadet ei tohi mudeliruumi veaks pidada.")
            End Using
            WriteFixture(filename, "0", "LINE", "230", "1")
            If DxfSorter.DxfPreparation.NeedsNormalization(filename) Then Throw New Exception("Toetatud sirge ei vaja ettevalmistust.")
            Console.WriteLine("PASS: ettevalmistus, tundmatud objektid, pööratud suund ja MTEXT-i laius.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub
    Private Sub WriteFixture(filename As String, ParamArray body As String())
        File.WriteAllLines(filename, {"0", "SECTION", "2", "ENTITIES"}.Concat(body).Concat({"0", "ENDSEC", "0", "EOF"}))
    End Sub
End Module
