Imports System.Globalization
Imports System.IO
' Leid 4 (kihid, duplikaadid) ja leid 5 (halvad failinimed). Kasutab ainult Drawing avalikku API-t.
Module LayerNameRegression
    Public Sub RunPartName()
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfSorter-layer-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            HiddenLayersAndDuplicates(temp)
            BadNamesDoNotStopExport(temp)
            ReservedAndDotNames(temp)
            LongNamesAreRejected(temp)
            CaseInsensitiveDuplicateWarning(temp)
            RelativeVectorsAreNotLocations(temp)
            Console.WriteLine("PASS: külmutatud/väljas/Defpoints kihid ja duplikaadid, keelatud märkidega nimed asendatakse, reserveeritud ja liiga pikad nimed jäävad salvestamata ilma teisi peatamata, korduvad nimed tõstutundetult; IMAGE, WIPEOUT, XLINE ja RAY suhtelised vektorid ei ole asukohad.")
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub

    Public Sub RunPosition()
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfSorter-layer-position-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            PositionFrozenLayerIsNotCutLayer(temp)
            PositionDuplicateOnCutLayer(temp)
            PositionHiddenLineLayerIsNotCutLayer(temp)
            Console.WriteLine("PASS: tabelirežiimis külmutatud kiht ei saa lõikekihiks ja duplikaat lõikekihil jäetakse välja; sama kehtib LINE/ARC kontuuri kohta külmutatud, väljas ja Defpoints kihil.")
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub

    ' ---- leid 4: PART_NAME-režiim ----
    Public Sub HiddenLayersAndDuplicates(temp As String)
        Dim input = Path.Combine(temp, "layers.dxf")
        File.WriteAllText(input, PartNameDrawing("PART_NAME=LAYERS\PQUANTITY=1\PTHICKNESS=5",
            DxfLine("FRZ", "10", "80", "40", "80"),
            DxfCircle("FRZ", "30", "60", "3"),
            DxfLine("OFF", "10", "90", "40", "90"),
            DxfLine("Defpoints", "50", "10", "90", "10"),
            DxfLine("", "100.004", "0", "0", "0.004"),
            DxfLine("GOOD", "20", "30", "60", "30")))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" Then Throw New Exception("Kihtidega joonis peab andma ühe valmis detaili")
        ' 4 kontuurijoont + auk + tavalise kihi joon; külmutatud, väljas, Defpoints ja täpne duplikaat (vastupidises suunas) jäävad välja
        If d.Parts(0).EntityCount <> 6 Then Throw New Exception("Külmutatud, väljalülitatud, Defpoints kihi ja duplikaatobjektid ei tohi detaili sattuda (oli " & d.Parts(0).EntityCount & ", peab olema 6)")
        If Not d.Warnings.Any(Function(w) w.Contains("jäeti välja") AndAlso w.Contains("FRZ") AndAlso w.Contains("OFF") AndAlso w.Contains("Defpoints") AndAlso w.Contains("duplikaat")) Then Throw New Exception("Väljajäetud objektide kohta peab olema hoiatus")
        If d.Warnings.Any(Function(w) w.Contains("lahtine ots")) Then Throw New Exception("Duplikaat ei tohi anda eksitavat lahtise otsa hoiatust")
        Dim files = d.Export(Path.Combine(temp, "out-layers"), "")
        Dim reopened = netDxf.DxfDocument.Load(files(0))
        If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 6 Then Throw New Exception("Väljundis peab olema 6 objekti")
        If reopened.Entities.All.Any(Function(e) {"FRZ", "OFF", "Defpoints"}.Contains(e.Layer.Name)) Then Throw New Exception("Väljundis ei tohi olla peidetud kihtide objekte")
        ' tolerantsist suurem nihe ei ole duplikaat
        File.WriteAllText(input, PartNameDrawing("PART_NAME=NEAR\PQUANTITY=1\PTHICKNESS=5", DxfLine("", "0", "0.5", "100", "0.5")))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).EntityCount <> 6 Then Throw New Exception("0,5 mm nihkega joon ei ole duplikaat")
    End Sub

    ' ---- Jüri otsus J4: keelatud märgid asendatakse (/ ja \ -> -, muud _), nimi muudetud-hoiatus; pikkuse piir eraldi ----
    Public Sub BadNamesDoNotStopExport(temp As String)
        Dim input = Path.Combine(temp, "names.dxf")
        Dim names = {"GOOD", "02/21", "Q?R", "C:D", "E*F", "G""H", "I<J>K", "L|M", "N\X", "T" & vbTab & "U", "../escape"}
        File.WriteAllText(input, NamedParts(names))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> names.Length OrElse d.Parts.Any(Function(p) p.Status <> "Valmis") Then Throw New Exception("Kõik nimedega detailid peavad olema valmis")
        Dim outFolder = Path.Combine(temp, "out-names")
        Dim files = d.Export(outFolder, "")
        If files.Count <> names.Length Then Throw New Exception("Üks halb nimi ei tohi teisi ekspordist välja jätta (" & files.Count & "/" & names.Length & ")")
        Dim expected = {"GOOD_1TK.dxf", "02-21_1TK.dxf", "Q_R_1TK.dxf", "C_D_1TK.dxf", "E_F_1TK.dxf", "G_H_1TK.dxf", "I_J_K_1TK.dxf", "L_M_1TK.dxf", "N-X_1TK.dxf", "T_U_1TK.dxf", "..-escape_1TK.dxf"}
        For i = 0 To expected.Length - 1
            If Path.GetFileName(files(i)) <> expected(i) OrElse Not File.Exists(files(i)) Then Throw New Exception("Vale failinimi: " & Path.GetFileName(files(i)) & " (oodatud " & expected(i) & ")")
        Next
        If files.Any(Function(f) Path.GetFullPath(Path.GetDirectoryName(f)) <> Path.GetFullPath(Path.Combine(outFolder, "5mm"))) Then Throw New Exception("Nimi ei tohi kaustast välja viia")
        If Not d.Warnings.Any(Function(w) w.StartsWith("Nimi muudetud:") AndAlso w.Contains("02/21") AndAlso w.Contains("02-21")) Then Throw New Exception("Nime muutmise kohta peab olema hoiatus 'algne -> uus'")
        If d.Warnings.Where(Function(w) w.StartsWith("Nimi muudetud:")).Count() <> names.Length - 1 Then Throw New Exception("Iga muudetud nime kohta peab olema üks hoiatus")
    End Sub

    Public Sub ReservedAndDotNames(temp As String)
        Dim input = Path.Combine(temp, "reserved.dxf")
        Dim names = {"CON", "nul", "com1", "LPT9", "PRN.1", "dot.", "GOOD"}
        File.WriteAllText(input, NamedParts(names))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Take(6).Any(Function(p) p.Status = "Valmis") OrElse d.Parts(6).Status <> "Valmis" Then Throw New Exception("Reserveeritud nimed ja lõpu punkt peavad saama veaoleku")
        Dim files = d.Export(Path.Combine(temp, "out-reserved"), "", includeQuantity:=False)
        If files.Count <> 1 OrElse Path.GetFileName(files(0)) <> "GOOD.dxf" Then Throw New Exception("Reserveeritud nimega detaile ei salvestata, GOOD salvestatakse")
        ' eesliide ja nimi eraldi on lubatud, kokku annavad seadme nime: see detail jääb salvestamata
        File.WriteAllText(input, NamedParts({"N", "OK"}))
        d = New DxfSorter.Drawing(input)
        files = d.Export(Path.Combine(temp, "out-reserved-prefix"), "CO", includeQuantity:=False)
        If files.Count <> 1 OrElse Path.GetFileName(files(0)) <> "COOK.dxf" OrElse d.Parts(0).Status = "Valmis" Then Throw New Exception("Eesliide 'CO' + nimi 'N' = CON ei tohi salvestuda")
    End Sub

    Public Sub LongNamesAreRejected(temp As String)
        Dim input = Path.Combine(temp, "long.dxf")
        Dim stem = New String("L"c, 299)
        File.WriteAllText(input, NamedParts({"GOOD", stem & "1", stem & "2"}))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse d.Parts.Skip(1).Any(Function(p) p.Status = "Valmis" OrElse Not p.Status.Contains("300") OrElse Not p.Status.Contains("12")) Then Throw New Exception("Liiga pika nimega detail saab veaoleku, mis nimetab pikkuse ja piiri")
        Dim files = d.Export(Path.Combine(temp, "out-long-1"), "EM_")
        If files.Count <> 1 OrElse Path.GetFileName(files(0)) <> "EM_GOOD_1TK.dxf" Then Throw New Exception("Liiga pikk nimi ei tohi eksporti peatada ega lühendatult salvestuda")
        If d.Warnings.Any(Function(w) w.StartsWith("Failinimi muudetud:")) Then Throw New Exception("Nime ei tohi lühendada")
        Dim count = d.Warnings.Count
        d.Export(Path.Combine(temp, "out-long-2"), "EM_")
        If d.Warnings.Count <> count Then Throw New Exception("Korduv eksport ei tohi hoiatusi dubleerida")
    End Sub

    Public Sub CaseInsensitiveDuplicateWarning(temp As String)
        Dim input = Path.Combine(temp, "case.dxf")
        File.WriteAllText(input, NamedParts({"Same", "same"}))
        Dim d As New DxfSorter.Drawing(input)
        If Not d.Warnings.Any(Function(w) w.StartsWith("Korduv detail")) Then Throw New Exception("Same/same on Windowsis sama failinimi, hoiatus puudub")
    End Sub

    ' ---- leid 4: tabelirežiim ----
    Public Sub PositionFrozenLayerIsNotCutLayer(temp As String)
        Dim input = Path.Combine(temp, "pos-frozen.dxf")
        File.WriteAllText(input, PositionDrawing(LayerTable("0|0|7", "CUT|0|7", "OLD|1|7"),
            DxfCircle("OLD", "60", "60", "3"), DxfCircle("OLD", "70", "60", "3"), DxfCircle("OLD", "80", "60", "3")))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 2 Then Throw New Exception("Külmutatud kiht ei tohi saada lõikekihiks (detaili objekte " & d.Parts(0).EntityCount & ", peab olema 2)")
        Dim files = d.Export(Path.Combine(temp, "out-pos-frozen"), "")
        If netDxf.DxfDocument.Load(files(0)).Entities.All.Any(Function(e) e.Layer.Name = "OLD") Then Throw New Exception("Väljundis ei tohi olla külmutatud kihi objekte")
    End Sub

    Public Sub PositionDuplicateOnCutLayer(temp As String)
        Dim input = Path.Combine(temp, "pos-dup.dxf")
        File.WriteAllText(input, PositionDrawing("", DxfCircle("CUT", "35", "35", "5"), DxfCircle("CUT", "35.004", "35", "5")))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 1 OrElse d.Parts(0).EntityCount <> 2 Then Throw New Exception("Dubleeritud ring lõikekihil peab jääma välja (objekte " & d.Parts(0).EntityCount & ", peab olema 2)")
        If Not d.Warnings.Any(Function(w) w.Contains("jäeti välja") AndAlso w.Contains("duplikaat")) Then Throw New Exception("Duplikaadi kohta peab olema hoiatus")
    End Sub

    ' Peidetud (külmutatud, väljas, Defpoints) kihi suletud LINE/ARC kontuur ei hääleta lõikekihi üle, nagu ei hääleta ka ring ja suletud polüjoon;
    ' muidu oleks lahtris kaks lõikekihi kandidaati ja iga positsioon saaks veaoleku "kihti ei saanud üheselt tuvastada".
    Public Sub PositionHiddenLineLayerIsNotCutLayer(temp As String)
        Dim input = Path.Combine(temp, "pos-hidden-lines.dxf")
        Dim shapes As New Dictionary(Of String, String) From {
            {"LINE", DxfLineBox("{0}", 60, 10, 90, 40)},
            {"ARC", DxfArc("{0}", "75", "25", "15", "0", "180") & DxfArc("{0}", "75", "25", "15", "180", "360")}}
        For Each layer In {"OLD", "OFF", "Defpoints"}
            For Each shape In shapes
                Dim what = shape.Key & " kontuur " & layer & " kihil"
                File.WriteAllText(input, PositionDrawing(LayerTable("0|0|7", "CUT|0|7", "OLD|1|7", "OFF|0|-7"), shape.Value.Replace("{0}", layer)))
                Dim d As New DxfSorter.Drawing(input)
                If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 2 Then Throw New Exception(what & " ei tohi saada lõikekihiks ega positsiooni tagasi lükata (" & PartState(d) & ", peab olema Valmis ja 2 objekti)")
                Dim files = d.Export(Path.Combine(temp, "out-pos-hidden-" & shape.Key & "-" & layer), "")
                If netDxf.DxfDocument.Load(files(0)).Entities.All.Any(Function(e) e.Layer.Name.Equals(layer, StringComparison.OrdinalIgnoreCase)) Then Throw New Exception("Väljundis ei tohi olla " & what)
            Next
        Next
        ' Lõikekihi enda LINE kontuur (väliskontuur LINE-dest) peab endiselt lõikekihiks saama.
        File.WriteAllText(input, PositionDrawing(LayerTable("0|0|7", "CUT|0|7", "OLD|1|7"), DxfLineBox("CUT", 60, 10, 90, 40) & DxfLineBox("OLD", 60, 50, 90, 70)))
        Dim visible As New DxfSorter.Drawing(input)
        If visible.Parts.Count <> 1 OrElse visible.Parts(0).Status <> "Valmis" OrElse visible.Parts(0).EntityCount <> 6 Then Throw New Exception("Nähtava lõikekihi LINE kontuur peab jääma detaili (" & PartState(visible) & ", peab olema Valmis ja 6 objekti)")
    End Sub

    ' Toetamata objekti asukoht on ainult kood 10. IMAGE-i ja WIPEOUT-i 11/12 (piksli U/V vektor), 13 (suurus pikslites), 14 (lõikepunktid) ning
    ' XLINE-i ja RAY 11 (suunavektor) ei ole joonise punktid: kauge objekt ei tohi päritolu juures olevat detaili tagasi lükata.
    Public Sub RelativeVectorsAreNotLocations(temp As String)
        Dim input = Path.Combine(temp, "relative-vectors.dxf")
        Dim text = "PART_NAME=VEC\PQUANTITY=1\PTHICKNESS=5"
        Dim imageLike = Function(kind As String, x As String, y As String) Pairs("0", kind, "8", "0", "10", x, "20", y, "30", "0", "11", "0.5", "21", "0", "31", "0", "12", "0", "22", "0.5", "32", "0", "13", "640", "23", "480", "14", "50", "24", "50")
        Dim lineLike = Function(kind As String, x As String, y As String, dx As String, dy As String) Pairs("0", kind, "8", "0", "10", x, "20", y, "30", "0", "11", dx, "21", dy, "31", "0")
        Dim distant = New Dictionary(Of String, String) From {
            {"IMAGE", imageLike("IMAGE", "5000", "5000")},
            {"WIPEOUT", imageLike("WIPEOUT", "5000", "5000")},
            {"XLINE", lineLike("XLINE", "5000", "5000", "1", "0")},
            {"RAY", lineLike("RAY", "5000", "5000", "0", "1")}}
        Dim inside = New Dictionary(Of String, String) From {
            {"IMAGE", imageLike("IMAGE", "50", "50")},
            {"WIPEOUT", imageLike("WIPEOUT", "50", "50")},
            {"XLINE", lineLike("XLINE", "50", "50", "1", "0")},
            {"RAY", lineLike("RAY", "50", "50", "0", "1")}}
        File.WriteAllText(input, PartNameDrawing(text))
        Dim control As New DxfSorter.Drawing(input)
        If control.Parts.Count <> 1 OrElse control.Parts(0).Status <> "Valmis" OrElse control.Parts(0).EntityCount <> 5 Then Throw New Exception("Võrdlusdetail ilma lisaobjektita peab olema valmis ja 5 objektiga")
        For Each kind In distant.Keys
            File.WriteAllText(input, PartNameDrawing(text, distant(kind)))
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 5 Then Throw New Exception("Kauge " & kind & " (suhtelised vektorid detaili kasti sees) ei tohi detaili tagasi lükata (" & PartState(d) & ")")
            If Not d.Warnings.Any(Function(w) w.Contains("jäeti vahele") AndAlso w.Contains(kind)) Then Throw New Exception("Kauge " & kind & " peab olema ignoreeritud hoiatusega, mis nimetab tüübi")
            ' Asukoht (kood 10) detaili kastis annab detailile endiselt veaoleku.
            File.WriteAllText(input, PartNameDrawing(text, inside(kind)))
            d = New DxfSorter.Drawing(input)
            If d.Parts(0).Status = "Valmis" OrElse Not d.Parts(0).Status.Contains(kind) Then Throw New Exception("Detaili kastis olev " & kind & " peab andma veaoleku, mis nimetab tüübi (oli '" & d.Parts(0).Status & "')")
        Next
    End Sub

    ' ---- fixtures ----
    Private Function Pairs(ParamArray values As String()) As String
        Return String.Join(vbLf, values) & vbLf
    End Function
    Private Function PartState(d As DxfSorter.Drawing) As String
        If d.Parts.Count = 0 Then Return "detaile 0"
        Return "olek '" & d.Parts(0).Status & "', objekte " & d.Parts(0).EntityCount.ToString(CultureInfo.InvariantCulture)
    End Function
    Private Function DxfLineBox(layer As String, x0 As Integer, y0 As Integer, x1 As Integer, y1 As Integer) As String
        Dim left = x0.ToString(CultureInfo.InvariantCulture), bottom = y0.ToString(CultureInfo.InvariantCulture)
        Dim right = x1.ToString(CultureInfo.InvariantCulture), top = y1.ToString(CultureInfo.InvariantCulture)
        Return DxfLine(layer, left, bottom, right, bottom) & DxfLine(layer, right, bottom, right, top) & DxfLine(layer, right, top, left, top) & DxfLine(layer, left, top, left, bottom)
    End Function
    Private Function DxfArc(layer As String, x As String, y As String, r As String, startAngle As String, endAngle As String) As String
        Return Pairs("0", "ARC") & If(layer = "", "", Pairs("8", layer)) & Pairs("10", x, "20", y, "40", r, "50", startAngle, "51", endAngle)
    End Function
    Private Function DxfLine(layer As String, x1 As String, y1 As String, x2 As String, y2 As String) As String
        Return Pairs("0", "LINE") & If(layer = "", "", Pairs("8", layer)) & Pairs("10", x1, "20", y1, "11", x2, "21", y2)
    End Function
    Private Function DxfCircle(layer As String, x As String, y As String, r As String) As String
        Return Pairs("0", "CIRCLE") & If(layer = "", "", Pairs("8", layer)) & Pairs("10", x, "20", y, "40", r)
    End Function
    ' layers: "nimi|lipud|värv", lipud 1 = külmutatud, negatiivne värv = väljas
    Private Function LayerTable(ParamArray layers As String()) As String
        Dim result = Pairs("0", "SECTION", "2", "TABLES", "0", "TABLE", "2", "LAYER", "70", layers.Length.ToString(CultureInfo.InvariantCulture))
        For Each layer In layers
            Dim f = layer.Split("|"c)
            result &= Pairs("0", "LAYER", "2", f(0), "70", f(1), "62", f(2), "6", "Continuous")
        Next
        Return result & Pairs("0", "ENDTAB", "0", "ENDSEC")
    End Function
    Private Function DxfRect(x As Integer) As String
        Dim a = x.ToString(CultureInfo.InvariantCulture), b = (x + 100).ToString(CultureInfo.InvariantCulture)
        Return DxfLine("", a, "0", b, "0") & DxfLine("", b, "0", b, "100") & DxfLine("", b, "100", a, "100") & DxfLine("", a, "100", a, "0") &
            DxfCircle("", (x + 75).ToString(CultureInfo.InvariantCulture), "75", "5")
    End Function
    Private Function DxfLabel(x As Integer, text As String) As String
        Return Pairs("0", "MTEXT", "10", (x + 20).ToString(CultureInfo.InvariantCulture), "20", "20", "1", text)
    End Function
    Private Function PartNameDrawing(text As String, ParamArray extra As String()) As String
        Return Pairs("0", "SECTION", "2", "HEADER", "0", "ENDSEC") & LayerTable("0|0|7", "FRZ|1|7", "OFF|0|-7", "Defpoints|0|7", "GOOD|0|7") &
            Pairs("0", "SECTION", "2", "ENTITIES") & DxfRect(0) & String.Concat(extra) & DxfLabel(0, text) & Pairs("0", "ENDSEC", "0", "EOF")
    End Function
    Private Function NamedParts(names As String()) As String
        Dim result = Pairs("0", "SECTION", "2", "HEADER", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES")
        For i = 0 To names.Length - 1
            result &= DxfRect(i * 200) & DxfLabel(i * 200, "PART_NAME=" & names(i) & "\PQUANTITY=1\PTHICKNESS=5")
        Next
        Return result & Pairs("0", "ENDSEC", "0", "EOF")
    End Function
    Private Function PositionDrawing(layers As String, ParamArray extra As String()) As String
        Return Pairs("0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1032", "0", "ENDSEC") & layers & Pairs("0", "SECTION", "2", "ENTITIES") &
            DxfLine("TABLE", "-10", "-1000", "-10", "200") & DxfLine("TABLE", "110", "-1000", "110", "200") &
            Pairs("0", "LWPOLYLINE", "8", "FRAME", "70", "1", "10", "0", "20", "0", "10", "100", "20", "0", "10", "100", "20", "80", "10", "0", "20", "80") &
            Pairs("0", "LWPOLYLINE", "8", "CUT", "70", "1", "10", "20", "20", "20", "42", "1", "10", "50", "20", "20", "10", "50", "20", "50", "10", "20", "20", "50") &
            DxfCircle("CUT", "35", "35", "5") & String.Concat(extra) &
            Pairs("0", "TEXT", "8", "INFO", "10", "10", "20", "70", "40", "2.5", "1", "Pos 2 - 2 pcs") &
            Pairs("0", "TEXT", "8", "TABLE", "10", "10", "20", "100", "40", "2.5", "1", "S=10") & Pairs("0", "ENDSEC", "0", "EOF")
    End Function
End Module
