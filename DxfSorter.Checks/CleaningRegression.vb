Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables
Imports DxfSorter

Module CleaningRegression
    Public Sub Run()
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfCleaner-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            Dim input = Path.Combine(temp, "input.dxf")
            Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
            document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
            Dim cut As New Layer("CUT"), notes As New Layer("NOTES")
            Dim line As New Line(New Vector3(0, 0, 0), New Vector3(10, 0, 0)) With {.Layer = cut}
            document.Entities.Add(line)
            document.Entities.Add(New Line(line.EndPoint, line.StartPoint) With {.Layer = cut})
            document.Entities.Add(New Line(line.StartPoint, line.EndPoint) With {.Layer = notes})
            document.Entities.Add(New Line(line.StartPoint, line.EndPoint) With {.Layer = cut, .Color = AciColor.Red})
            document.Entities.Add(New Line(New Vector3(0, 0.000001, 0), New Vector3(10, 0.000001, 0)) With {.Layer = cut})
            Dim annotated = DirectCast(line.Clone(), Line)
            annotated.XData.Add(New XData(New ApplicationRegistry("META")))
            document.Entities.Add(annotated)
            document.Entities.Add(New Circle(New Vector3(5, 5, 0), 2) With {.Layer = cut})
            document.Entities.Add(New Text("PART_NAME=TEST", New Vector3(4, 4, 0), 2) With {.Layer = notes})
            document.Entities.Add(New AlignedDimension(New Vector2(0, 0), New Vector2(10, 0), 4))
            document.Entities.Add(New Line(New Vector3(20, 20, 0), New Vector3(20, 20, 0)))
            Dim hatchPath As New HatchBoundaryPath(New EntityObject() {New Circle(New Vector3(30, 30, 0), 3)})
            document.Entities.Add(New Hatch(HatchPattern.Solid, New HatchBoundaryPath() {hatchPath}, False))
            Dim block As New netDxf.Blocks.Block("PreservedBlock", New EntityObject() {New Text("Inside block", Vector3.Zero, 2)})
            document.Entities.Add(New Insert(block, New Vector3(50, 50, 0)))
            If Not document.Save(input) Then Throw New Exception("Puhastaja testjoonise loomine ebaõnnestus")
            Dim original = File.ReadAllBytes(input)
            Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
            If plan.OriginalCount <> 12 OrElse plan.KeptCount <> 9 OrElse plan.Removed("Duplikaadid") <> 1 OrElse plan.Removed("Tekst") <> 1 OrElse plan.Removed("Mõõdud") <> 1 Then Throw New Exception("Puhastaja peab eemaldama ainult täpse samakihilise duplikaadi, teksti ja mõõdu")
            Dim output = Path.Combine(temp, "clean.dxf")
            plan.Export(output)
            Dim reopened = DxfDocument.Load(output)
            If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 9 OrElse reopened.DrawingVariables.InsUnits <> netDxf.Units.DrawingUnits.Millimeters Then Throw New Exception("Puhastatud DXF peab avanema samade ühikutega")
            If reopened.Entities.Inserts.Single().Block.Entities.Count <> 1 Then Throw New Exception("Ploki sisutekst peab säilima")
            If Not original.SequenceEqual(File.ReadAllBytes(input)) Then Throw New Exception("Puhastaja ei tohi algfaili muuta")
            Try
                plan.Export(output)
                Throw New Exception("Puhastaja ei tohi väljundfaili üle kirjutada")
            Catch ex As IOException
            End Try
            Dim options As New CleaningOptions With {.RemoveText = False, .RemoveDimensions = False, .RemoveDuplicates = False}
            plan = DrawingCleaner.Analyze(input, options)
            If plan.RemovedCount <> 0 Then Throw New Exception("Kõik puhastusvalikud peavad olema valikulised")
            options.RemoveHatches = True
            options.RemoveZeroLengthLines = True
            options.ExcludedLayers.Add("NOTES")
            plan = DrawingCleaner.Analyze(input, options)
            If plan.Removed("Täited") <> 1 OrElse plan.Removed("Nullpikkus") <> 1 OrElse plan.Removed("Kiht") <> 2 Then Throw New Exception("Täited, nullpikkus ja valitud kiht peavad olema eraldi kontrollitavad")
            options.ExcludedLayers.UnionWith(plan.Layers)
            plan = DrawingCleaner.Analyze(input, options)
            If plan.KeptCount <> 0 Then Throw New Exception("Kõigi kihtide eemaldamise eelkontroll peab näitama tühja joonist")
            Try
                plan.Export(Path.Combine(temp, "empty.dxf"))
                Throw New Exception("Puhastaja ei tohi tühja joonist salvestada")
            Catch ex As InvalidOperationException
            End Try
            Dim text = File.ReadAllText(input)
            Dim marker As New System.Text.RegularExpressions.Regex("^\s*0\r?\nLINE\r?\n", System.Text.RegularExpressions.RegexOptions.Multiline)
            If Not marker.IsMatch(text) Then Throw New Exception("Testi DXF LINE märget ei leitud")
            text = marker.Replace(text, "0" & vbLf & "ACAD_PROXY_ENTITY" & vbLf, 1)
            Dim unsupported = Path.Combine(temp, "unsupported.dxf")
            File.WriteAllText(unsupported, text)
            Try
                ' 18.12.2026: mõõtude valikuga eemaldatakse rakenduse objekt hoiatusega (ProxyAndLayouts); ilma selleta jääb keeld.
                DrawingCleaner.Analyze(unsupported, New CleaningOptions With {.RemoveDimensions = False})
                Throw New Exception("Toetamata objekti ei tohi puhastamisel vaikselt kaotada")
            Catch ex As InvalidDataException
            End Try
            CheckHatchIslands(temp)
            CheckBom(temp)
            CheckWipeout(temp)
            CheckSheetDecor(temp)
            CheckLayerRules(temp)
            CheckIges(temp)
            CheckTableAndOle(temp)
            CheckLeaderText(temp)
            LegacyDxf(temp)
            BrokenGroup(temp)
        ProxyAndLayouts(temp)
            Console.WriteLine("PASS: puhastaja valikud, täpsed duplikaadid, kihid/värvid/XData, algfail, plokid, ühikud ja keeldumised.")
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub

    ' Tabel (ACAD_TABLE) ja manustatud OLE-objekt (nurgatempli logo plokis): netDxf ei loe neid. Tabel eemaldatakse teksti valikuga,
    ' OLE alati; mõlemad on aruandes. Ilma teksti valikuta keeldutakse, et tabel ei kaoks vaikselt.
    Private Sub CheckTableAndOle(folder As String)
        Dim input = Path.Combine(folder, "table-ole.dxf")
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
        document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(10, 0, 0)))
        document.Entities.Add(New Text("X", New Vector3(1, 1, 0), 2))
        Dim block As New netDxf.Blocks.Block("Tempel", New EntityObject() {New Line(New Vector3(0, 0, 0), New Vector3(5, 0, 0))})
        document.Entities.Add(New Insert(block, New Vector3(50, 50, 0)))
        If Not document.Save(input) Then Throw New Exception("Tabeli/OLE testjoonise loomine ebaõnnestus")
        ' Esimene LINE on plokis (BLOCKS on enne ENTITIES): selle ette OLE2FRAME, teise LINE ette ACAD_TABLE.
        Dim marker As New System.Text.RegularExpressions.Regex("^ *0\r?\nLINE\r?\n", System.Text.RegularExpressions.RegexOptions.Multiline)
        Dim found = 0
        Dim text = marker.Replace(File.ReadAllText(input), Function(m)
                                                                 found += 1
                                                                 If found = 1 Then Return "0" & vbLf & "OLE2FRAME" & vbLf & "5" & vbLf & "FFF1" & vbLf & "8" & vbLf & "0" & vbLf & m.Value
                                                                 If found = 2 Then Return "0" & vbLf & "ACAD_TABLE" & vbLf & "5" & vbLf & "FFF2" & vbLf & "8" & vbLf & "0" & vbLf & m.Value
                                                                 Return m.Value
                                                             End Function)
        If found < 2 Then Throw New Exception("Tabeli/OLE testjoonise LINE märkeid ei leitud")
        File.WriteAllText(input, text)
        Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
        If plan.OriginalCount <> 5 OrElse plan.KeptCount <> 2 OrElse plan.Removed("Tekst") <> 2 OrElse plan.Removed("Muud") <> 1 Then Throw New Exception("Puhastaja peab tabeli ja OLE-objekti eemaldama ja aruandes loendama")
        If Not plan.Warnings.Any(Function(w) w.Contains("ACAD_TABLE")) OrElse Not plan.Warnings.Any(Function(w) w.Contains("OLE")) Then Throw New Exception("Tabeli ja OLE eemaldamisest peab tulema teade")
        Try
            DrawingCleaner.Analyze(input, New CleaningOptions With {.RemoveText = False})
            Throw New Exception("Tabelit ei tohi ilma teksti valikuta vaikselt kaotada")
        Catch ex As InvalidDataException
        End Try
    End Sub

    ' Viitejoon (LEADER) ja selle tekst (MTEXT, mille küljes on viitejoon): netDxf ei eemalda seotud teksti enne viitejoont. Vaikimisi
    ' eemaldatakse mõlemad; kui mõõdud/viitejooned säilitatakse, jääb ka seotud tekst alles ja sellest tuleb teade (1.12.22: SolidWorksi DXF-id).
    ' 15.12.2026: R12 ja versioonita DXF (CAM-eksport) puhastatakse teksti tasemel: eemaldatakse ainult tekst, mõõt ja täpne duplikaat
    ' (ka vastassuunaline sirge), POLYLINE koos tippudega jääb, kõik muu baidiliselt samaks; eelvaade avaneb.
    Private Sub LegacyDxf(folder As String)
        Dim body = String.Join(vbCrLf, {
            "0", "SECTION", "2", "ENTITIES",
            "0", "LINE", "8", "0", "10", "0.0", "20", "0.0", "30", "0.0", "11", "100.0", "21", "0.0", "31", "0.0",
            "0", "LINE", "8", "0", "10", "100.0", "20", "0.0", "30", "0.0", "11", "0.0", "21", "0.0", "31", "0.0",
            "0", "TEXT", "8", "0", "10", "5.0", "20", "5.0", "30", "0.0", "40", "2.5", "1", "PL5",
            "0", "DIMENSION", "8", "0", "2", "*D1", "10", "0.0", "20", "0.0", "30", "0.0", "70", "1",
            "0", "POLYLINE", "8", "0", "66", "1", "70", "1",
            "0", "VERTEX", "8", "0", "10", "0.0", "20", "10.0", "30", "0.0",
            "0", "VERTEX", "8", "0", "10", "50.0", "20", "10.0", "30", "0.0",
            "0", "VERTEX", "8", "0", "10", "50.0", "20", "40.0", "30", "0.0",
            "0", "SEQEND", "8", "0",
            "0", "CIRCLE", "8", "0", "10", "25.0", "20", "25.0", "30", "0.0", "40", "5.0",
            "0", "ENDSEC", "0", "EOF", ""})
        For Each prefix In {String.Join(vbCrLf, {"0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1009", "0", "ENDSEC",
                                                     "0", "SECTION", "2", "TABLES", "0", "TABLE", "2", "LAYER", "70", "1",
                                                     "0", "LAYER", "2", "BLACK", "70", "0", "62", "0", "6", "CONTINUOUS", "0", "ENDTAB", "0", "ENDSEC", ""}), ""}
            Dim input = Path.Combine(folder, If(prefix = "", "versioonita.dxf", "r12.dxf"))
            File.WriteAllText(input, prefix & body, System.Text.Encoding.ASCII)
            Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
            If plan.OriginalCount <> 6 OrElse plan.KeptCount <> 3 OrElse plan.Removed("Tekst") <> 1 OrElse plan.Removed("Mõõdud") <> 1 OrElse plan.Removed("Duplikaadid") <> 1 Then
                Throw New Exception($"Vana DXF ({Path.GetFileName(input)}): oodati 6 → 3 (tekst, mõõt, duplikaat), saadi {plan.OriginalCount} → {plan.KeptCount}.")
            End If
            Dim output = Path.Combine(folder, Path.GetFileNameWithoutExtension(input) & "_puhas.dxf")
            plan.Export(output)
            Dim written = File.ReadAllText(output)
            If written.Contains("TEXT") OrElse written.Contains("DIMENSION") OrElse Not written.Contains("SEQEND") OrElse written.Split("VERTEX").Length <> 4 Then Throw New Exception("Vana DXF: väljundis peab POLYLINE koos tippudega alles olema ja tekst/mõõt kadunud.")
            If prefix <> "" AndAlso Not written.Contains("AC1009") Then Throw New Exception("Vana DXF: versioon peab jääma samaks.")
            Dim preview = plan.CreatePreviewDocument()
            If preview Is Nothing OrElse preview.Entities.All.Count() <> 3 Then Throw New Exception("Vana DXF: eelvaates peab olema 3 objekti (sirge, polüjoon, ring).")
        Next
    End Sub

    ' 15.12.2026: GROUP viitab kustutatud ja korduvale objektile -> netDxf ei loe; puhastaja eemaldab ainult need viited.
    ' 18.12.2026 (päris joonised, repos ei ole): DXF-is olev rakenduse objekt (ACAD_PROXY_ENTITY, AutoCAD Mechanicu sümbol) eemaldatakse
    ' mõõtude valikuga; mitme paberilehega joonisel on mitteaktiivse lehe objektid plokis *Paper_SpaceN ja loetakse lehe objektideks.
    Private Sub ProxyAndLayouts(folder As String)
        Dim input = Path.Combine(folder, "proxy.dxf")
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2004)
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(10, 0, 0)))
        If Not document.Save(input) Then Throw New Exception("Proxy testjoonise loomine ebaõnnestus")
        Dim lines = File.ReadAllLines(input).ToList()
        Dim section = Enumerable.Range(0, lines.Count - 1).First(Function(i) lines(i).Trim() = "2" AndAlso lines(i + 1).Trim() = "ENTITIES")
        Dim finish = Enumerable.Range(section, lines.Count - 1 - section).First(Function(i) (i - section) Mod 2 = 0 AndAlso lines(i).Trim() = "0" AndAlso lines(i + 1).Trim() = "ENDSEC")
        lines.InsertRange(finish, {"0", "ACAD_PROXY_ENTITY", "5", "FFF0", "100", "AcDbEntity", "8", "0", "100", "AcDbProxyEntity", "90", "498", "91", "500", "70", "0"})
        File.WriteAllLines(input, lines)
        Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
        If plan.KeptCount <> 1 OrElse plan.Removed("Muud") <> 1 OrElse Not plan.Warnings.Any(Function(w) w.Contains("ACAD_PROXY_ENTITY")) Then
            Throw New Exception("DXF-i rakenduse objekt peab mõõtude valikuga eemalduma (Muud 1, hoiatus); jäi " & plan.KeptCount)
        End If
        Try
            DrawingCleaner.Analyze(input, New CleaningOptions With {.RemoveDimensions = False})
            Throw New Exception("Rakenduse objekti ei tohi vaikselt kaotada, kui mõõte ei eemaldata.")
        Catch ex As InvalidDataException
        End Try

        Dim sheets = Path.Combine(folder, "lehed.dxf")
        Dim multi As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2004)
        multi.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(10, 0, 0)))
        multi.Layouts.Add(New netDxf.Objects.Layout("LEHT_002"))
        multi.Entities.ActiveLayout = "LEHT_002"
        multi.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(20, 0, 0)))
        multi.Entities.Add(New Circle(New Vector3(5, 5, 0), 2))
        multi.Entities.ActiveLayout = "Model"
        If Not multi.Save(sheets) Then Throw New Exception("Mitme lehega testjoonise loomine ebaõnnestus")
        Dim sheetPlan = DrawingCleaner.Analyze(sheets, New CleaningOptions())
        If sheetPlan.KeptCount <> 1 Then Throw New Exception("Mitme paberilehega joonis peab puhastuma (mudelis 1 sirge); jäi " & sheetPlan.KeptCount)
    End Sub
    Private Sub BrokenGroup(folder As String)
        Dim input = Path.Combine(folder, "group.dxf")
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2004)
        Dim a As New Line(New Vector3(0, 0, 0), New Vector3(10, 0, 0)), b As New Line(New Vector3(0, 5, 0), New Vector3(10, 5, 0))
        document.Entities.Add(a) : document.Entities.Add(b)
        document.Groups.Add(New netDxf.Objects.Group("G1", New EntityObject() {a, b}))
        If Not document.Save(input) Then Throw New Exception("Grupiga testjoonise loomine ebaõnnestus")
        Dim lines = File.ReadAllLines(input).ToList()
        Dim at = Enumerable.Range(0, lines.Count - 1).First(Function(i) lines(i).Trim() = "340" AndAlso lines(i + 1).Trim() = a.Handle)
        lines.InsertRange(at, {"340", "FFFFF", "340", a.Handle})
        File.WriteAllLines(input, lines)
        Dim unreadable = DxfStructureCheck.Load(input) Is Nothing
        Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
        If plan.KeptCount <> 2 Then Throw New Exception("Vigase grupiga joonis peab puhastuma (2 sirget).")
        If unreadable AndAlso Not plan.Warnings.Any(Function(w) w.Contains("GROUP")) Then Throw New Exception("Parandatud grupist peab olema märkus.")
        If Not unreadable Then Console.WriteLine("Märkus: netDxf luges vigase grupiga faili ka ise (grupi parandust ei läinud vaja).")
    End Sub

    Private Sub CheckLeaderText(folder As String)
        Dim input = Path.Combine(folder, "leader.dxf")
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
        document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(40, 0, 0)))
        document.Entities.Add(New Leader("R5", New Vector2() {New Vector2(10, 0), New Vector2(20, 10), New Vector2(30, 10)}))
        If Not document.Save(input) Then Throw New Exception("Viitejoone testjoonise loomine ebaõnnestus")
        Dim reloaded = DxfDocument.Load(input)
        If Not reloaded.Entities.MTexts.Any(Function(t) t.Reactors.Count > 0) Then Throw New Exception("Testjoonise viitejoone tekst peab olema viitejoonega seotud")
        Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
        If plan.KeptCount <> 1 OrElse plan.Removed("Tekst") <> 1 OrElse plan.Removed("Mõõdud") <> 1 Then Throw New Exception("Vaikimisi peab viitejoon ja selle tekst eemalduma, joon jääma (jäi " & plan.KeptCount & ")")
        Dim output = Path.Combine(folder, "leader-clean.dxf")
        plan.Export(output)
        If DxfDocument.Load(output).Entities.All.Count() <> 1 Then Throw New Exception("Puhastatud viitejoonega DXF peab sisaldama ainult joont")
        plan = DrawingCleaner.Analyze(input, New CleaningOptions With {.RemoveText = False})
        If plan.KeptCount <> 1 OrElse plan.Removed("Mõõdud") <> 2 Then Throw New Exception("Eemaldatud viitejoone tekst kaob koos viitejoonega ja loetakse viitejoone osaks")
        plan = DrawingCleaner.Analyze(input, New CleaningOptions With {.RemoveDimensions = False})
        If plan.KeptCount <> 3 OrElse plan.Removed("Tekst") <> 0 OrElse Not plan.Warnings.Any(Function(w) w.Contains("Viitejoonega seotud")) Then Throw New Exception("Säilitatud viitejoone tekst peab alles jääma ja sellest peab tulema teade")
    End Sub

    ' Kattemask (WIPEOUT) ei ole lõikegeomeetria: DXF-ist ja DWG-st eemaldatakse see alati (aruandes Muud) koos märkusega;
    ' maski all olnud joon jääb alles. Enne jäi mask DXF-i sisse ja DWG lükati tagasi.
    Private Sub CheckWipeout(folder As String)
        Dim input = Path.Combine(folder, "mask.dxf")
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(40, 0, 0)))
        document.Entities.Add(New Line(New Vector3(5, 5, 0), New Vector3(15, 5, 0)))
        document.Entities.Add(New Wipeout(0, 0, 20, 10))
        If Not document.Save(input) Then Throw New Exception("Maskiga testjoonise loomine ebaõnnestus")
        Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions With {.RemoveText = False, .RemoveDimensions = False, .RemoveDuplicates = False})
        If plan.OriginalCount <> 3 OrElse plan.KeptCount <> 2 OrElse plan.Removed("Muud") <> 1 OrElse Not plan.Warnings.Any(Function(note) note.Contains("WIPEOUT")) Then
            Throw New Exception("Kattemask peab DXF-ist alati välja jääma (Muud 1, märkus): " & plan.KeptCount & " / " & String.Join(" | ", plan.Warnings))
        End If
        Dim output = Path.Combine(folder, "mask-clean.dxf")
        plan.Export(output)
        Dim reopened = DxfDocument.Load(output)
        If reopened Is Nothing OrElse reopened.Entities.Wipeouts.Any() OrElse reopened.Entities.Lines.Count() <> 2 Then Throw New Exception("Puhastatud DXF-is ei tohi maski olla ja mõlemad jooned peavad alles olema")

        Dim dwgFile = Path.Combine(folder, "mask.dwg")
        Dim cad As New ACadSharp.CadDocument
        cad.Entities.Add(New ACadSharp.Entities.Line With {.StartPoint = New CSMath.XYZ(0, 0, 0), .EndPoint = New CSMath.XYZ(40, 0, 0)})
        Dim mask As New ACadSharp.Entities.Wipeout() With {.InsertPoint = New CSMath.XYZ(0, 0, 0)}
        For Each corner In {New CSMath.XY(0, 0), New CSMath.XY(20, 0), New CSMath.XY(20, 10), New CSMath.XY(0, 0)}
            mask.ClipBoundaryVertices.Add(corner)
        Next
        cad.Entities.Add(mask)
        ACadSharp.IO.DwgWriter.Write(dwgFile, cad)
        Dim dwgPlan = DrawingCleaner.Analyze(dwgFile, New CleaningOptions With {.RemoveText = False, .RemoveDimensions = False, .RemoveDuplicates = False})
        If dwgPlan.KeptCount <> 1 OrElse dwgPlan.Removed("Muud") <> 1 OrElse Not dwgPlan.Warnings.Any(Function(note) note.Contains("WIPEOUT")) Then
            Throw New Exception("Kattemask peab DWG-st alati välja jääma (Muud 1, märkus): " & dwgPlan.KeptCount & " / " & String.Join(" | ", dwgPlan.Warnings))
        End If
    End Sub

    Private Sub CheckBom(folder As String)
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2010)
        document.Entities.Add(New Circle(Vector3.Zero, 3))
        document.Entities.Add(New Text("Õõnes", Vector3.Zero, 2))
        Dim source = Path.Combine(folder, "bom.dxf"), output = Path.Combine(folder, "bom-clean.dxf")
        document.Save(source)
        Dim text = File.ReadAllText(source)
        File.WriteAllText(source, text, New System.Text.UTF8Encoding(True))
        Dim plan = DrawingCleaner.Analyze(source, New CleaningOptions With {.RemoveText = False})
        plan.Export(output)
        Dim reopened = DxfStructureCheck.Load(output)
        If plan.KeptCount <> 2 OrElse reopened.Entities.Texts.Single().Value <> "Õõnes" Then Throw New Exception("UTF-8 BOM ja täpitähed ei tohi puhastamist rikkuda.")
    End Sub

    Private Sub CheckHatchIslands(folder As String)
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2013)
        Dim outer As New HatchBoundaryPath(New EntityObject() {New Circle(Vector3.Zero, 5)})
        Dim hole As New HatchBoundaryPath(New EntityObject() {New Circle(Vector3.Zero, 2)})
        document.Entities.Add(New Hatch(HatchPattern.Solid, New HatchBoundaryPath() {outer, hole}, False))
        Dim source = Path.Combine(folder, "hatch-island.dxf"), output = Path.Combine(folder, "hatch-island-clean.dxf")
        document.Save(source)
        Dim lines = File.ReadAllText(source).Replace(vbCr, "").Split(ChrW(10))
        Dim inHatch = False, boundary = 0
        For i = 0 To lines.Length - 2 Step 2
            If lines(i).Trim() = "0" Then inHatch = lines(i + 1).Trim() = "HATCH"
            If inHatch AndAlso lines(i).Trim() = "92" Then
                lines(i + 1) = If(boundary = 0, "1", "16")
                boundary += 1
            End If
        Next
        If boundary <> 2 Then Throw New Exception("Kontrolljoonisel peab olema välispiir ja sisemine ava.")
        File.WriteAllText(source, String.Join(vbLf, lines))
        DrawingCleaner.Analyze(source, New CleaningOptions()).Export(output)
        Dim after = File.ReadAllText(output).Replace(vbCr, "").Split(ChrW(10)), flags As New List(Of String)
        inHatch = False
        For i = 0 To after.Length - 2 Step 2
            If after(i).Trim() = "0" Then inHatch = after(i + 1).Trim() = "HATCH"
            If inHatch AndAlso after(i).Trim() = "92" Then flags.Add(after(i + 1).Trim())
        Next
        If Not flags.SequenceEqual(New String() {"1", "16"}) Then Throw New Exception("Täite välispiiri ja ava märgistus peab säilima DXF-väljundis.")
        Dim read = DxfDocument.Load(output)
        If read Is Nothing OrElse read.Entities.Hatches.Single().BoundaryPaths.Count <> 2 Then Throw New Exception("Täite ava ei tohi kaduda.")
        Dim circles = read.Entities.Hatches.Single().BoundaryPaths.SelectMany(Function(p) p.Edges).OfType(Of HatchBoundaryPath.Arc)().Select(Function(a) a.Radius).OrderBy(Function(r) r).ToList()
        If Not circles.SequenceEqual(New Double() {2, 5}) Then Throw New Exception("Täite piiride geomeetria peab säilima.")
    End Sub

    ' 1.13.33: SolidWorksi joonis, kus kõik on ühel kihil. Vormistus leitakse kuju järgi (SheetDecor) ja on aruandes; valiku saab välja lülitada.
    ' Paberiformaadi mõõdus ristkülik ilma kirjanurgata jääb alles (võib olla detail), samuti teljejoone tüüpi joon, mis ei läbi ava keset.
    ' 1.13.45: CAD-i vormistuskihid nime järgi (LayerRules). Inventor: Dimension (ISO) ja Hidden (ISO) välja, Visible (ISO) ja painde
    ' keskjoon alles; valik välja lülitatud = kõik alles. Kihinimede näited kaustast E:\Puhastamatta joonised.
    ' 1.13.46: IGES (tollides) → DXF mm: ristkülik 4 sirgest, ring, peidetud sirge välja, 3D-pind (128) märkuses.
    Private Sub CheckIges(folder As String)
        Dim lines As New List(Of String) From {"Lehemeister IGES".PadRight(72) & "S      1",
            "1H,,1H;,4Htest,8Htest.igs,4Htest,4Htest,32,38,6,308,15,4Htest,1.0,".PadRight(72) & "G      1",
            "1,2HIN,1,0.1,15H20261221.120000,0.001,1000.0,4Hjyri,4HFINE,11,0;".PadRight(72) & "G      2"}
        Dim items = {(110, "110,0.0,0.0,0.0,4.0,0.0,0.0;", "00000000"), (110, "110,4.0,0.0,0.0,4.0,2.0,0.0;", "00000000"),
                     (110, "110,4.0,2.0,0.0,0.0,2.0,0.0;", "00000000"), (110, "110,0.0,2.0,0.0,0.0,0.0,0.0;", "00000000"),
                     (100, "100,0.0,1.0,1.0,1.25,1.0,1.25,1.0;", "00000000"), (110, "110,0.5,0.5,0.0,1.5,0.5,0.0;", "01000000"),
                     (128, "128,1,1,1,1,0,0,1,0,0,0.0,0.0,1.0,1.0,0.0,0.0,1.0,1.0,1.0,1.0,1.0,1.0,0.0,0.0,0.0,1.0,0.0,0.0,0.0,1.0,0.0,1.0,1.0,0.0,0.0,1.0,0.0,1.0;", "00000000")}
        Dim directory As New List(Of String), parameters As New List(Of String)
        For i = 0 To items.Length - 1
            Dim chunks = Enumerable.Range(0, (items(i).Item2.Length + 63) \ 64).Select(Function(k) items(i).Item2.Substring(k * 64, Math.Min(64, items(i).Item2.Length - k * 64))).ToList()
            Dim de = 2 * i + 1
            directory.Add(String.Format("{0,8}{1,8}{2,8}{3,8}{4,8}{5,8}{6,8}{7,8}{8,8}D{9,7}", items(i).Item1, parameters.Count + 1, 0, 1, 0, 0, 0, 0, items(i).Item3, de))
            directory.Add(String.Format("{0,8}{1,8}{2,8}{3,8}{4,8}{5,8}{6,8}{7,8}{8,8}D{9,7}", items(i).Item1, 0, 0, chunks.Count, 0, "", "", "", 0, de + 1))
            For Each chunk In chunks
                parameters.Add(chunk.PadRight(64) & de.ToString().PadLeft(8) & "P" & (parameters.Count + 1).ToString().PadLeft(7))
            Next
        Next
        lines.AddRange(directory) : lines.AddRange(parameters)
        Dim input = Path.Combine(folder, "plaat.igs")
        File.WriteAllLines(input, lines)
        Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
        If plan.KeptCount <> 5 OrElse Not plan.Warnings(0).StartsWith("IGES teisendati DXF-iks (tollid", StringComparison.Ordinal) OrElse Not plan.Warnings(0).Contains("128 × 1") OrElse
            Not plan.Warnings(0).Contains("1 peidetud") Then Throw New Exception("IGES: alles " & plan.KeptCount & ", märkus: " & plan.Warnings(0))
        Dim summary = ""
        Dim document = IgesDrawing.ToDocument(File.ReadAllBytes(input), summary)
        Dim circle = document.Entities.Circles.Single()
        If Math.Abs(circle.Radius - 6.35) > 0.0001 OrElse Math.Abs(circle.Center.X - 25.4) > 0.0001 OrElse
            Math.Abs(document.Entities.Lines.Max(Function(l) Math.Max(l.StartPoint.X, l.EndPoint.X)) - 101.6) > 0.0001 Then Throw New Exception("IGES: tollid ei läinud millimeetriteks.")
    End Sub

    Private Sub CheckLayerRules(folder As String)
        If LayerRules.RoleOf("Visible (ISO)") <> "lõige" OrElse LayerRules.RoleOf("Bend Centerline (ISO)") <> "paine" OrElse LayerRules.RoleOf("1 Kontur") <> "lõige" Then Throw New Exception("Kihireegel: lõike- või paindekihi roll on vale.")
        For Each item In {("Hidden (ISO)", "varjatud"), ("60 Måttsättning", "mõõdud"), ("AM_7", "keskjoon"), ("TITLEBLOCK", "vormistus"), ("EMT-PARTSLIST", "vormistus"),
                          ("MITOITUS", "mõõdud"), ("HATCH", "viirutus"), ("3 Centrum", "keskjoon"), ("Border (ISO)", "vormistus"), ("TXT", "tekst")}
            If LayerRules.RoleOf(item.Item1) <> item.Item2 Then Throw New Exception("Kihireegel: " & item.Item1 & " → " & If(LayerRules.RoleOf(item.Item1), "(puudub)") & ", oodati " & item.Item2)
        Next
        For Each kept In {"0", "Visible (ISO)", "Visible Narrow (ISO)", "Bend Centerline (ISO)", "CUSTOM", "CONTOUR", "LAYER_1", "1 Kontur", "AM_0", "WHITE", "Sketch Geometry (ISO)"}
            If LayerRules.Removes(kept) Then Throw New Exception("Kihireegel eemaldaks lõikekihi " & kept & " (" & LayerRules.RoleOf(kept) & ").")
        Next
        Dim input = Path.Combine(folder, "kihid.dxf")
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
        Dim visible As New Layer("Visible (ISO)"), dims As New Layer("Dimension (ISO)"), hidden As New Layer("Hidden (ISO)"), bend As New Layer("Bend Centerline (ISO)")
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(100, 0, 0)) With {.Layer = visible})
        document.Entities.Add(New Line(New Vector3(100, 0, 0), New Vector3(100, 50, 0)) With {.Layer = visible})
        document.Entities.Add(New Line(New Vector3(100, 50, 0), New Vector3(0, 50, 0)) With {.Layer = visible})
        document.Entities.Add(New Line(New Vector3(0, 50, 0), New Vector3(0, 0, 0)) With {.Layer = visible})
        document.Entities.Add(New Line(New Vector3(30, 0, 0), New Vector3(30, 50, 0)) With {.Layer = bend})
        document.Entities.Add(New Line(New Vector3(0, -10, 0), New Vector3(100, -10, 0)) With {.Layer = dims})
        document.Entities.Add(New Line(New Vector3(0, 60, 0), New Vector3(100, 60, 0)) With {.Layer = hidden})
        document.Save(input)
        Dim ruled = DrawingCleaner.Analyze(input, New CleaningOptions With {.RemoveRuleLayers = True})
        If ruled.KeptCount <> 5 OrElse ruled.RuleLayers.Count <> 2 OrElse Not ruled.Warnings.Any(Function(w) w.StartsWith("Kihireeglite järgi", StringComparison.Ordinal)) Then
            Throw New Exception("Kihireeglid: alles " & ruled.KeptCount & ", reegli kihte " & ruled.RuleLayers.Count & " (oodati 5 ja 2 koos märkusega).")
        End If
        Dim plain = DrawingCleaner.Analyze(input, New CleaningOptions())
        If plain.KeptCount <> 7 OrElse plain.RuleLayers.Count <> 0 Then Throw New Exception("Kihireeglid väljas: alles " & plain.KeptCount & ", oodati 7.")
    End Sub

    Private Sub CheckSheetDecor(folder As String)
        Dim input = Path.Combine(folder, "leht.dxf")
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
        Dim box = Sub(x As Double, y As Double, w As Double, h As Double)
                      document.Entities.Add(New Line(New Vector3(x, y, 0), New Vector3(x + w, y, 0)))
                      document.Entities.Add(New Line(New Vector3(x + w, y, 0), New Vector3(x + w, y + h, 0)))
                      document.Entities.Add(New Line(New Vector3(x + w, y + h, 0), New Vector3(x, y + h, 0)))
                      document.Entities.Add(New Line(New Vector3(x, y + h, 0), New Vector3(x, y, 0)))
                  End Sub
        box(0, 0, 297, 210)
        document.Entities.Add(New Line(New Vector3(187, 0, 0), New Vector3(187, 30, 0)))
        document.Entities.Add(New Line(New Vector3(187, 30, 0), New Vector3(297, 30, 0)))
        document.Entities.Add(New Line(New Vector3(187, 15, 0), New Vector3(297, 15, 0)))
        document.Entities.Add(New Circle(New Vector3(280, 8, 0), 3))
        box(50, 100, 100, 50)
        document.Entities.Add(New Circle(New Vector3(100, 125, 0), 5))
        document.Entities.Add(New Line(New Vector3(100, 115, 0), New Vector3(100, 135, 0)) With {.Linetype = netDxf.Tables.Linetype.Center})
        document.Entities.Add(New Line(New Vector3(70, 100, 0), New Vector3(70, 150, 0)) With {.Linetype = netDxf.Tables.Linetype.Center})
        box(200, 100, 6, 50)
        Dim mark As New netDxf.Blocks.Block("SW_CENTERMARKSYMBOL_0", New EntityObject() {New Line(New Vector3(-2, 0, 0), New Vector3(2, 0, 0))})
        document.Entities.Add(New Insert(mark, New Vector3(100, 125, 0)))
        Dim own As New netDxf.Blocks.Block("OmaPlokk", New EntityObject() {New Circle(Vector3.Zero, 2)})
        document.Entities.Add(New Insert(own, New Vector3(130, 110, 0)))
        document.Entities.Add(New Text("M 1:1", New Vector3(200, 20, 0), 3))
        If Not document.Save(input) Then Throw New Exception("Vormistusega testjoonise loomine ebaõnnestus")
        Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
        If plan.Removed("Vormistus") <> 14 OrElse plan.Removed("Tekst") <> 1 OrElse plan.KeptCount <> 7 Then
            Throw New Exception("Joonise vormistus: oodati 14 eemaldatut ja 7 allesjäänut, saadi " & plan.Removed("Vormistus").ToString() & " ja " & plan.KeptCount.ToString() & ".")
        End If
        For Each word In {"lehe raam", "külgvaade", "teljejooni", "SolidWorksi", "paindejooned"}
            If Not plan.Warnings.Any(Function(w) w.Contains(word)) Then Throw New Exception("Joonise vormistuse eemaldamine peab olema hoiatustes: " & word)
        Next
        Dim off = DrawingCleaner.Analyze(input, New CleaningOptions With {.RemoveSheetDecor = False})
        If off.Removed("Vormistus") <> 0 OrElse off.KeptCount <> 21 Then Throw New Exception("Väljalülitatud valikuga ei tohi vormistust eemaldada.")

        ' Paljas A4-mõõdus plaat avadega ja tekstiga: raami tunnuseid (kirjanurk) ei ole, midagi ei eemaldata.
        Dim plateFile = Path.Combine(folder, "plaat.dxf")
        document = New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
        box(0, 0, 297, 210)
        document.Entities.Add(New Circle(New Vector3(50, 50, 0), 10))
        document.Entities.Add(New Text("S355 5 mm", New Vector3(100, 100, 0), 5))
        If Not document.Save(plateFile) Then Throw New Exception("Plaadi testjoonise loomine ebaõnnestus")
        Dim plate = DrawingCleaner.Analyze(plateFile, New CleaningOptions())
        If plate.Removed("Vormistus") <> 0 OrElse plate.KeptCount <> 5 Then Throw New Exception("Paberi mõõdus detaili kontuuri ei tohi raamiks pidada.")
        If Not plate.Warnings.Any(Function(w) w.Contains("kirjanurka")) Then Throw New Exception("Paberi mõõdus ristküliku allesjätmine peab olema hoiatustes.")
    End Sub
End Module
