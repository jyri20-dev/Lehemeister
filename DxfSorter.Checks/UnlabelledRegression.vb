Imports System.Globalization
Imports System.IO

' Sildita režiim (1.6.0): joonis ilma PART_NAME- ja positsioonimärgeteta läheb eraldajasse; iga suletud väliskontuur koos aukudega on
' detail, mis ootab kinnitust (paksus, kogus). Raam tekstiga ja alla 2 mm kujundid (nooled) ei ole detailid; failinimest loetakse
' nimi, positsioon, paksus ja kogus.
Friend Module UnlabelledRegression
    Private folder As String

    Public Sub Run()
        folder = Path.Combine(Path.GetTempPath(), "Unlabelled-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            FileNameCases()
            SinglePart()
            FrameWithText()
            SheetFrameWithoutText()
            SeveralParts()
            LongFileName()
            ArrowAndOpenLines()
            BulgeContour()
            NoClosedContour()
            LabelledUnchanged()
            PlateLabels()
            Console.WriteLine("PASS: sildita režiim — failinimi (pos/s/tk), üks detail aukudega, raam tekstiga ja leheraam välja, mitu detaili, nool ja lahtised jooned välja, kaarega polüjoon, suletud kontuurita joonis, kinnitus ja eksport, siltidega joonis muutmata, plaadi sildid (koostu vaated välja, painde jooned tippudes).")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    Private Sub FileNameCases()
        Dim none As String = Nothing
        Dim cases As New List(Of (File As String, Name As String, Position As String, Thickness As String, Quantity As Integer?)) From {
            ("090926-1_pos1_s4_1tk_P.dwg", "090926-1", "1", "4", 1),
            ("ABC_pos2_s6_3tk.dxf", "ABC", "2", "6", 3),
            ("Kronstein 2,5mm 2tk.dxf", "Kronstein", none, "2.5", 2),
            ("Plaat_7 pos. 3 2,5 mm 4 tk.dxf", "Plaat_7", "3", "2.5", 4),
            ("plaat t= 10 3 pcs.dxf", "plaat", none, "10", 3),
            ("plaat_ettevalmistatud_import.dxf", "plaat", none, none, Nothing),
            ("plaat_t10.dxf", "plaat", none, "10", Nothing),
            ("s4.dxf", "s4", none, none, Nothing),
            ("detail_ettevalmistatud.dxf", "detail", none, none, Nothing),
            ("21044278.dwg", "21044278", none, none, Nothing)}
        For Each c In cases
            Dim meta = DxfSorter.FileNameMetadata.Parse(Path.Combine(folder, c.File))
            If meta.Name <> c.Name OrElse meta.Position <> c.Position OrElse meta.Thickness <> c.Thickness OrElse Not Nullable.Equals(meta.Quantity, c.Quantity) Then Throw New Exception("Failinimi " & c.File & ": " & meta.Name & " / " & If(meta.Position, "-") & " / " & If(meta.Thickness, "-") & " / " & If(meta.Quantity.HasValue, meta.Quantity.Value.ToString(), "-"))
        Next
    End Sub

    ' 100 x 60 plaat neljast LINE-ist + auk + lahtine mõõtjoon kaugel: üks detail (5 objekti), ootab kinnitust, failinimest pos/paksus/kogus.
    Private Sub SinglePart()
        Dim input = Path.Combine(folder, "plaat_pos3_s5_2tk.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(50, 30, 5), LineXY(200, 200, 300, 200)))
        If DxfSorter.Drawing.HasDetailLabels(input) Then Throw New Exception("Siltideta joonisel ei ole silte")
        Dim d As New DxfSorter.Drawing(input)
        If d.Mode <> DxfSorter.DrawingMode.Unlabelled Then Throw New Exception("Režiim peab olema Unlabelled")
        If d.Parts.Count <> 1 Then Throw New Exception("Üks detail, leiti " & d.Parts.Count)
        Dim p = d.Parts(0)
        If Not p.IsUnlabelled OrElse p.IsReady OrElse p.Status <> DxfSorter.Part.ConfirmStatus Then Throw New Exception("Sildita detail peab ootama kinnitust: " & p.Status)
        If p.Name <> "plaat" OrElse p.Quantity <> 2 OrElse p.Thickness <> "5" OrElse p.EntityCount <> 5 Then Throw New Exception("Failinime andmed ja geomeetria: " & p.Name & " " & p.Quantity & " " & p.Thickness & " " & p.EntityCount)
        If Not d.SupportsContourChoice Then Throw New Exception("Sildita režiimis peab kontuuri käsitsi valik olema võimalik")
        If d.Shapes().Count <> 6 Then Throw New Exception("Kuvatav geomeetria peab sisaldama ka lahtist joont: " & d.Shapes().Count)
        Try
            d.Export(Path.Combine(folder, "out-unconfirmed"), "")
            Throw New Exception("Kinnitamata detaili ei tohi salvestada")
        Catch ex As InvalidOperationException
        End Try
        Dim bad = d.ConfirmPart(p, "liiga_pikk_nimi_siin", 2, "5")
        If bad.Success Then Throw New Exception("Liiga pikk nimi peab keelduma")
        bad = d.ConfirmPart(p, "plaat", 0, "5")
        If bad.Success Then Throw New Exception("Kogus 0 peab keelduma")
        bad = d.ConfirmPart(p, "plaat", 1, "abc")
        If bad.Success Then Throw New Exception("Vigane paksus peab keelduma")
        Dim ok = d.ConfirmPart(p, "plaat", 2, "4,5")
        If Not ok.Success OrElse Not p.IsReady OrElse p.Thickness <> "4.5" Then Throw New Exception("Kinnitus: " & ok.Message)
        Dim files = d.Export(Path.Combine(folder, "out"), "")
        If files.Count <> 1 OrElse Not files(0).EndsWith(Path.Combine("4.5mm", "plaat_2TK.dxf"), StringComparison.Ordinal) Then Throw New Exception("Eksport: " & String.Join(";", files))
        Dim reopened = netDxf.DxfDocument.Load(files(0))
        If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 5 Then Throw New Exception("Väljund peab sisaldama 4 joont ja augu")
        Dim sidecar = File.ReadAllText(files(0) & ".json")
        If Not sidecar.Contains("""operator""") OrElse Not sidecar.Contains("""confirmed"": true") Then Throw New Exception("Andmefail peab märkima operaatori kinnituse: " & sidecar)
        ' Paksuseta kinnitus: kaust Paksuseta.
        Dim empty = d.ConfirmPart(p, "plaat", 1, "")
        If Not empty.Success OrElse p.Thickness IsNot Nothing Then Throw New Exception("Tühi paksus peab olema lubatud")
        files = d.Export(Path.Combine(folder, "out2"), "")
        If Not files(0).Contains(DxfSorter.Drawing.NoThicknessFolder) Then Throw New Exception("Paksuseta detail kausta Paksuseta: " & files(0))
    End Sub

    ' Raam 400 x 300 (suletud LWPOLYLINE) tekstiga ja selle sees detail: raam jäetakse välja, detail leitakse.
    Private Sub FrameWithText()
        Dim input = Path.Combine(folder, "raamiga.dxf")
        File.WriteAllText(input, Doc(ClosedPolyXY(0, 0, 400, 300), TextXY(300, 20, "Joonis 123 / kirjanurk"), RectXY(50, 50, 150, 110), CircleXY(100, 80, 5)))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 1 OrElse d.Parts(0).EntityCount <> 5 OrElse d.Parts(0).Name <> "raamiga" Then Throw New Exception("Raam tekstiga ei ole detail: " & Describe(d))
        If Not d.Warnings.Any(Function(w) w.StartsWith("Raam või kirjanurk jäeti välja", StringComparison.Ordinal)) Then Throw New Exception("Raami hoiatus puudub")
    End Sub

    ' Leheraam ilma tekstita, sees kaks detaili, millest ühel on auk: raam välja, kaks detaili.
    Private Sub SheetFrameWithoutText()
        Dim input = Path.Combine(folder, "leht.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 0, 500, 400), RectXY(50, 50, 150, 110), CircleXY(100, 80, 5), RectXY(200, 50, 260, 110)))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 2 OrElse d.Parts(0).EntityCount <> 5 OrElse d.Parts(1).EntityCount <> 4 Then Throw New Exception("Leheraam ei ole detail: " & Describe(d))
        If d.Parts(0).Name <> "leht_1" OrElse d.Parts(1).Name <> "leht_2" Then Throw New Exception("Mitme detaili nimed: " & Describe(d))
        ' Plaat kahe auguga ei ole raam: augud on detaili osa.
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(20, 30, 5), CircleXY(80, 30, 5)))
        d = New DxfSorter.Drawing(input)
        If d.Parts.Count <> 1 OrElse d.Parts(0).EntityCount <> 6 Then Throw New Exception("Plaat kahe auguga on üks detail: " & Describe(d))
    End Sub

    ' Pikk failinimi (nt 13112026TP_EK-6-02_Sõlm_s-2): soovitatud nimi peab mahtuma 12 märgi sisse, et detaili saaks kohe kinnitada.
    Private Sub LongFileName()
        Dim input = Path.Combine(folder, "13112026TP_EK-6-02_Solm_s-2.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 100, 50, 130), CircleXY(100, 115, 10)))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 2 Then Throw New Exception("Pika nimega joonis: " & Describe(d))
        If d.Parts.Any(Function(p) p.Name.Length > DxfSorter.Drawing.MaxPartNameLength) OrElse d.Parts(0).Name = d.Parts(1).Name OrElse Not d.Parts(0).Name.EndsWith("_1", StringComparison.Ordinal) Then Throw New Exception("Soovitatud nimed peavad mahtuma: " & Describe(d))
        For Each p In d.Parts
            Dim result = d.ConfirmPart(p, p.Name, 1, "8")
            If Not result.Success Then Throw New Exception("Pika failinimega detaili kinnitus: " & result.Message)
        Next
    End Sub

    ' Kolm eraldi detaili (ristkülik, ring, L-kuju) ülalt alla ja vasakult paremale: nimed _1.._3.
    Private Sub SeveralParts()
        Dim input = Path.Combine(folder, "kolm.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 100, 50, 130), CircleXY(100, 115, 10), LShape(0, 0)))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 3 Then Throw New Exception("Kolm detaili: " & Describe(d))
        If d.Parts(0).Name <> "kolm_1" OrElse d.Parts(0).EntityCount <> 4 OrElse d.Parts(1).EntityCount <> 1 OrElse d.Parts(2).EntityCount <> 6 Then Throw New Exception("Järjekord ülalt alla, vasakult paremale: " & Describe(d))
        For Each p In d.Parts
            If Not d.ConfirmPart(p, p.Name, 1, "8").Success Then Throw New Exception("Kinnitus " & p.Name)
        Next
        Dim files = d.Export(Path.Combine(folder, "kolm-out"), "")
        If files.Count <> 3 OrElse files.Any(Function(f) Not f.Contains(Path.DirectorySeparatorChar & "8mm" & Path.DirectorySeparatorChar)) Then Throw New Exception("Kolm faili kausta 8mm: " & String.Join(";", files))
    End Sub

    ' Mõõdunoole täidetud polüjoon (1,5 x 0,5) ja lahtised mõõtjooned ei ole detailid; detail leitakse.
    Private Sub ArrowAndOpenLines()
        Dim input = Path.Combine(folder, "nool.dxf")
        Dim arrow = Pairs("0", "LWPOLYLINE", "8", "DIM", "70", "1", "10", "0", "20", "75", "10", "1.5", "20", "75.25", "10", "0", "20", "75.5")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), arrow, LineXY(0, 70, 100, 70), LineXY(0, 62, 0, 72)))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 1 OrElse d.Parts(0).EntityCount <> 4 Then Throw New Exception("Nool ja mõõtjooned ei ole detail: " & Describe(d))
        If Not d.Warnings.Any(Function(w) w.Contains("mm kujundit jäeti välja")) Then Throw New Exception("Väikese kujundi hoiatus puudub: " & String.Join(" | ", d.Warnings))
    End Sub

    ' Ümarnurkne plaat (suletud LWPOLYLINE bulge'idega) on sildita režiimis detail.
    Private Sub BulgeContour()
        Dim input = Path.Combine(folder, "ymar.dxf")
        File.WriteAllText(input, Doc(Pairs("0", "LWPOLYLINE", "70", "1", "10", "10", "20", "0", "10", "90", "20", "0", "42", "0.414", "10", "100", "20", "10", "10", "100", "20", "50", "42", "0.414", "10", "90", "20", "60", "10", "10", "20", "60", "42", "0.414", "10", "0", "20", "50", "10", "0", "20", "10", "42", "0.414"), CircleXY(50, 30, 4)))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 1 OrElse d.Parts(0).EntityCount <> 2 Then Throw New Exception("Kaarega polüjoon on detail: " & Describe(d))
        If Not d.ConfirmPart(d.Parts(0), "ymar", 1, "3").Success Then Throw New Exception("Kinnitus")
        Dim files = d.Export(Path.Combine(folder, "ymar-out"), "")
        Dim reopened = netDxf.DxfDocument.Load(files(0))
        If reopened Is Nothing OrElse reopened.Entities.Polylines2D.Single().Vertexes.Count <> 8 OrElse Math.Abs(reopened.Entities.Polylines2D.Single().Vertexes(1).Bulge - 0.414) > 0.000001 Then Throw New Exception("Bulge peab väljundis säilima")
    End Sub

    ' Ainult lahtised jooned: ühtegi detaili, selge hoiatus, erindit ei visata (peaaken näitab tühja tabelit ja hoiatust).
    Private Sub NoClosedContour()
        Dim input = Path.Combine(folder, "lahtine.dxf")
        File.WriteAllText(input, Doc(LineXY(0, 0, 100, 0), LineXY(100, 0, 100, 60), TextXY(10, 10, "märkus")))
        Dim d As New DxfSorter.Drawing(input)
        If d.Mode <> DxfSorter.DrawingMode.Unlabelled OrElse d.Parts.Count <> 0 OrElse Not d.Warnings.Any(Function(w) w.Contains("suletud väliskontuuri ei leitud")) Then Throw New Exception("Lahtine joonis: " & Describe(d) & " | " & String.Join(" | ", d.Warnings))
    End Sub

    ' Siltidega joonis käitub nagu varem: režiim PartName, sildita kood ei sekku; HasDetailLabels = True.
    Private Sub LabelledUnchanged()
        Dim input = Path.Combine(folder, "silt_s9.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Pairs("0", "MTEXT", "10", "50", "20", "30", "1", "PART_NAME=Plate\PQUANTITY=3\PTHICKNESS=5")))
        If Not DxfSorter.Drawing.HasDetailLabels(input) Then Throw New Exception("Siltidega joonisel on sildid")
        Dim d As New DxfSorter.Drawing(input)
        If d.Mode <> DxfSorter.DrawingMode.PartName OrElse d.Parts.Count <> 1 OrElse d.Parts(0).Name <> "Plate" OrElse d.Parts(0).Thickness <> "5" OrElse Not d.Parts(0).IsReady OrElse d.Parts(0).IsUnlabelled Then Throw New Exception("PART_NAME-režiim muutus: " & Describe(d))
        If d.FileName.Thickness <> "9" Then Throw New Exception("Failinime andmed on teabeks ka siltidega joonisel")
    End Sub

    Private Function Describe(d As DxfSorter.Drawing) As String
        Return String.Join("; ", d.Parts.Select(Function(p) p.Name & " q=" & p.Quantity & " t=" & If(p.Thickness, "-") & " n=" & p.EntityCount & " " & p.Status))
    End Function

    Private Function N(value As Double) As String
        Return value.ToString("0.###", CultureInfo.InvariantCulture)
    End Function
    Private Function Pairs(ParamArray values As String()) As String
        Return String.Join(vbLf, values) & vbLf
    End Function
    ' Koostejoonis + detailid (kasutaja 15.12.2026): koostu vaade ilma sildita jääb välja; detail = kontuur sildi "Pl. 5mm … / Antall: 2 stk"
    ' kohal. Painde jooned (kiht Hidden (ISO)) lõpevad kontuuri tippudes, kontuur peab ikka sulguma; kogus 2 × 3 (failinimi "3tk").
    Private Sub PlateLabels()
        Dim input = Path.Combine(folder, "kronstein - 3tk.dxf")
        Dim outline = LineXY(0, 10, 20, 10) & LineXY(20, 10, 30, 0) & LineXY(30, 0, 60, 0) & LineXY(60, 0, 60, 120) & LineXY(60, 120, 30, 120) & LineXY(30, 120, 20, 110) & LineXY(20, 110, 0, 110) & LineXY(0, 110, 0, 10)
        Dim bends = Pairs("0", "LINE", "8", "Hidden (ISO)", "10", "20", "20", "10", "11", "20", "21", "110") & Pairs("0", "LINE", "8", "Hidden (ISO)", "10", "30", "20", "0", "11", "30", "21", "120")
        Dim label = Pairs("0", "MTEXT", "8", "DIM", "10", "0", "20", "-8", "40", "3", "71", "1", "1", "Pl. 5mm AISI 316L\PAntall: 2 stk")
        Dim view = RectXY(0, 300, 200, 360) & CircleXY(30, 330, 5)
        File.WriteAllText(input, Doc(outline, bends, CircleXY(45, 60, 4), label, view))
        Dim d As New DxfSorter.Drawing(input)
        If d.Mode <> DxfSorter.DrawingMode.Unlabelled OrElse d.Parts.Count <> 1 Then Throw New Exception("Plaadi sildiga joonis: oodati 1 detail, leiti " & d.Parts.Count & " (" & String.Join("; ", d.Warnings) & ")")
        Dim p = d.Parts(0)
        If p.Thickness <> "5" OrElse p.Quantity <> 6 OrElse p.EntityCount <> 11 Then Throw New Exception($"Plaadi silt: paksus {p.Thickness}, kogus {p.Quantity}, objekte {p.EntityCount} (oodati 5, 6, 11)")
        If p.IsReady Then Throw New Exception("Plaadi sildiga detail ootab kinnitust (kogus on korrutis).")
        If Not p.Note.Contains("AISI 316L") Then Throw New Exception("Märkuses peab olema sildi tekst: " & p.Note)
    End Sub

    Private Function LineXY(x0 As Double, y0 As Double, x1 As Double, y1 As Double) As String
        Return Pairs("0", "LINE", "8", "0", "10", N(x0), "20", N(y0), "11", N(x1), "21", N(y1))
    End Function
    Private Function RectXY(x0 As Double, y0 As Double, x1 As Double, y1 As Double) As String
        Return LineXY(x0, y0, x1, y0) & LineXY(x1, y0, x1, y1) & LineXY(x1, y1, x0, y1) & LineXY(x0, y1, x0, y0)
    End Function
    Private Function ClosedPolyXY(x0 As Double, y0 As Double, x1 As Double, y1 As Double) As String
        Return Pairs("0", "LWPOLYLINE", "8", "FRAME", "70", "1", "10", N(x0), "20", N(y0), "10", N(x1), "20", N(y0), "10", N(x1), "20", N(y1), "10", N(x0), "20", N(y1))
    End Function
    Private Function CircleXY(x As Double, y As Double, r As Double) As String
        Return Pairs("0", "CIRCLE", "8", "0", "10", N(x), "20", N(y), "40", N(r))
    End Function
    Private Function TextXY(x As Double, y As Double, text As String) As String
        Return Pairs("0", "TEXT", "8", "0", "10", N(x), "20", N(y), "40", "3", "1", text)
    End Function
    ' L-kuju 60 x 40 kuuest joonest.
    Private Function LShape(x As Double, y As Double) As String
        Return LineXY(x, y, x + 60, y) & LineXY(x + 60, y, x + 60, y + 15) & LineXY(x + 60, y + 15, x + 20, y + 15) & LineXY(x + 20, y + 15, x + 20, y + 40) & LineXY(x + 20, y + 40, x, y + 40) & LineXY(x, y + 40, x, y)
    End Function
    Private Function Doc(ParamArray entities As String()) As String
        Return Pairs("0", "SECTION", "2", "HEADER", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") & String.Concat(entities) & Pairs("0", "ENDSEC", "0", "EOF")
    End Function
End Module
