Imports System.Globalization
Imports System.IO
Imports System.Text
Imports ACadSharp
Imports ACadSharp.Entities
Imports ACadSharp.IO
Imports ACadSharp.Tables

' 1.0.5 J7 sisendid GitHubi teel: DWG (AutoCAD 2004 ja uuem) teisendab olemasolev NativeDwgConversion (ACadSharp 3.8.0)
' nagu peaaknas, eraldaja loeb tulemuse; binaarne DXF ja AutoCADi koodilehtede nimed loeb eraldaja ise.
' Joonised luuakse siin ACadSharp kirjutajaga või käsitsi; ühtegi kliendi joonist ei kasutata. Iga juhtum jookseb eraldi,
' et ebaõnnestumisel näeks korraga kõiki vigaseid juhtumeid. (1.0.5 DwgRegression.vb põhjal; alamprotsessi, mälu- ja ajapiiri
' ning DWG versioonipiiri kontrolle siin ei ole: GitHubi DWG-tee on teine ja eraldi protsess tuleb E3 Workeriga.)
Module CadInputRegression
    Private ReadOnly failures As New List(Of String)
    Private temp As String

    Public Sub Run()
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        failures.Clear()
        temp = Path.Combine(Path.GetTempPath(), "DxfSorter-input-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            Dim mixed = {"Õäöü-1", "Деталь-2", "Šaht-ž3", "部品-4"}
            For Each version In {ACadVersion.AC1024, ACadVersion.AC1027, ACadVersion.AC1032}
                Dim v = version
                Check($"DWG {v} (Unicode) = DXF", Sub() SameAsDxf(v, "ansi_1252", mixed))
            Next
            ' AutoCAD 2004 DWG hoiab teksti oma koodilehes. Kaug-Ida koodilehtedega (ANSI_932 jt) DWG ei läbi GitHubi teisenduse
            ' netDxf-i kontrolli ja läheb puhastaja teele (teadaolev piirang, E3 Worker); DXF-is loetakse kõiki koodilehti (allpool).
            For Each c In {("ansi_1250", {"Łódź-ą1", "Plain-2", "Ćwik-3"}), ("ansi_1251", {"Деталь-1", "Plain-2", "Деталь-3"}), ("ansi_1252", {"Õäöü-1", "Plain-2", "Ünn-3"}),
                           ("ansi_1257", {"Šaht-ž1", "Plain-2", "Ūdens-3"})}
                Dim spec = c
                Check($"DWG AC1018 (AutoCAD 2004) koodilehega {spec.Item1}", Sub() SameAsDxf(ACadVersion.AC1018, spec.Item1, spec.Item2))
            Next
            Check("DWG positsioonitabel (tabelirežiim)", AddressOf PositionTableDwg)
            Check("DWG paberiruumi objektid ei ole detailid", AddressOf PaperSpaceInDwg)
            Check("DWG .dxf laiendiga: tuvastus sisu järgi, eraldaja annab selge teate", AddressOf DwgNamedDxf)
            Check("DWG: ELLIPSE detaili kastis annab vea ainult sellele detailile", AddressOf UnsupportedInDwg)
            Check("DWG: eraldamisel jäetakse lõikamata objekt (3DFACE) välja ja loendatakse; kahjutud lugemisteated", AddressOf SkippedInExtraction)
            Check("netDxf-ile loetamatu SPLINE detailidest väljas ei takista salvestamist", AddressOf NarrowedCadSource)
            For Each c In LegacyPages()
                Dim spec = c
                Check($"koodileht {spec.Item1}: nimi ja salvestamine", Sub() LegacyPageExport(spec.Item1, spec.Item2, spec.Item3))
            Next
            Check("binaarne DXF (ACadSharp kirjutaja) = ASCII DXF, R2018", Sub() BinaryFromWriter(ACadVersion.AC1032, "ansi_1252", mixed))
            Check("binaarne DXF (ACadSharp kirjutaja) = ASCII DXF, R2004 ansi_1251", Sub() BinaryFromWriter(ACadVersion.AC1018, "ansi_1251", {"Деталь-1", "Plain-2", "Деталь-3"}))
            Check("käsitsi kokku pandud binaarne DXF (R13+, 2-baidine grupikood)", Sub() HandMadeBinary(True))
            Check("käsitsi kokku pandud binaarne DXF (R12, 1-baidine grupikood ja 255 laiendus)", Sub() HandMadeBinary(False))
            Check("kärbitud binaarne DXF annab eestikeelse teate", AddressOf TruncatedBinary)
            Check("binaarne DXF peaakna teel: ettevalmistust ei vaja, sildid leitakse", AddressOf BinaryMainWindowRoute)
        Finally
            Directory.Delete(temp, True)
        End Try
        If failures.Count > 0 Then Throw New Exception("DWG, binaarse DXF ja koodilehtede kontrollid ebaõnnestusid (" & failures.Count & "):" & vbLf & String.Join(vbLf, failures))
        Console.WriteLine("PASS: DWG (AC1018 ANSI_1250-1257, AC1024, AC1027, AC1032) NativeDwgConversioni kaudu ja binaarne DXF annavad sama tulemuse mis ASCII DXF; koodilehed (1250-1258, 874, 932, 936, 949, 950, DOS866, BIG5, GB2312, KSC5601 jt) loevad nimed ja salvestavad; .dxf nimega DWG tuvastatakse sisu järgi.")
    End Sub

    Private Sub Check(name As String, test As Action)
        Try
            test()
        Catch ex As Exception
            failures.Add("  - " & name & ": " & ex.GetType().Name & ": " & ex.Message.Split(ChrW(10))(0))
        End Try
    End Sub

    ' DWG nagu CAD-programmi salvestatud. ACadSharp 3.8.0 uus CadDocument kirjutab tabelistiili tühja tekstistiili viitega, mille
    ' NativeDwgConversion hoiatuse tõttu tagasi lükkab; seepärast käib dokument läbi netDxf-i (nagu NativeDwgRegression.vb-s):
    ' ACadSharp DXF -> netDxf -> DXF (R2013, UTF-8) -> ACadSharp -> DWG soovitud versiooni ja koodilehega.
    Private Sub WriteDwg(dwgPath As String, doc As CadDocument)
        Dim staging = dwgPath & ".staging.dxf", relay = dwgPath & ".relay.dxf"
        DxfWriter.Write(staging, doc, False)
        Dim viaNetDxf = netDxf.DxfDocument.Load(staging)
        viaNetDxf.DrawingVariables.AcadVer = netDxf.Header.DxfVersion.AutoCad2013
        viaNetDxf.Save(relay)
        Dim imported = DxfReader.Read(relay)
        For Each record In imported.BlockRecords
            For Each terminal In record.Entities.OfType(Of Seqend)().ToList()
                record.Entities.Remove(terminal)
            Next
        Next
        imported.Header.Version = doc.Header.Version
        imported.Header.CodePage = doc.Header.CodePage
        DwgWriter.Write(dwgPath, imported)
        File.Delete(staging) : File.Delete(relay)
    End Sub

    ' DWG läheb sama teed mis peaaknas: NativeDwgConversion.TryConvertForExtraction teisendab DXF-iks ja eraldaja loeb selle.
    Private Function LoadDwg(dwgPath As String) As DxfSorter.Drawing
        Dim skipped As String = Nothing
        Return LoadDwg(dwgPath, skipped)
    End Function

    Private Function LoadDwg(dwgPath As String, ByRef skipped As String) As DxfSorter.Drawing
        Dim output = Path.Combine(temp, Path.GetFileNameWithoutExtension(dwgPath) & "-" & Guid.NewGuid().ToString("N").Substring(0, 8) & ".dxf")
        Dim reason As String = Nothing
        If Not DxfSorter.NativeDwgConversion.TryConvertForExtraction(dwgPath, output, reason, skipped) Then Throw New Exception("DWG teisendus ebaõnnestus: " & reason)
        Return New DxfSorter.Drawing(output)
    End Function

    ' Detailide eraldamisel jäetakse objekt, mida ei lõigata (siin 3DFACE detailidest väljas), välja ja loendatakse; tavaline
    ' teisendus (CAD-import) lükkab sama faili endiselt tagasi. Päris AutoCADi DWG geomeetriat mitte mõjutavad hoiatused on kahjutud.
    Private Sub SkippedInExtraction()
        Dim doc = BuildDocument(ACadVersion.AC1032, "ansi_1252", {"Face-1", "Face-2"})
        doc.ModelSpace.Entities.Add(New Face3D With {.FirstCorner = New CSMath.XYZ(5000, 0, 0), .SecondCorner = New CSMath.XYZ(5010, 0, 0), .ThirdCorner = New CSMath.XYZ(5010, 10, 5), .FourthCorner = New CSMath.XYZ(5000, 10, 5)})
        Dim stem = Path.Combine(temp, "face3d")
        WriteDwg(stem & ".dwg", doc)
        Dim reason As String = Nothing
        If DxfSorter.NativeDwgConversion.TryConvert(stem & ".dwg", stem & "-strict.dxf", reason) OrElse Not reason.Contains("3DFACE") Then Throw New Exception("Tavaline DWG teisendus peab 3DFACE-iga faili tagasi lükkama, põhjus: " & reason)
        Dim skipped As String = Nothing
        AssertParts(LoadDwg(stem & ".dwg", skipped), {"Face-1", "Face-2"}, "3DFACE-iga DWG eraldamisel")
        If skipped <> "1 x 3DFACE" Then Throw New Exception("Väljajäetud objektid peavad olema loendatud ('1 x 3DFACE'), sai " & skipped)
        For Each message In {"Reactor with handle 4A2 not found", "Unlisted object with DXF name ACDBDETAILVIEWSTYLE has been read as an UnknownNonGraphicalObject"}
            If Not DxfSorter.DwgNotices.IsHarmless(message) Then Throw New Exception("Kahjutu DWG teade: " & message)
        Next
        For Each message In {"Could not read LINE", "Reactor with handle 4A2 not found extra", "", Nothing}
            If DxfSorter.DwgNotices.IsHarmless(message) Then Throw New Exception("Ei ole kahjutu: " & message)
        Next
    End Sub

    ' Iga detail: 100 x 60 ristkülik neljast LINE-ist + auk (5 objekti) ja PART_NAME/QUANTITY/THICKNESS infotekst. Kogus on 2 + i, paksus 5 + i.
    Private Function BuildDocument(version As ACadVersion, codePage As String, names As String()) As CadDocument
        Dim doc As New CadDocument()
        doc.Header.Version = version
        doc.Header.CodePage = codePage
        For i = 0 To names.Length - 1
            Dim x = i * 200.0
            Dim corners = {New CSMath.XYZ(x, 0, 0), New CSMath.XYZ(x + 100, 0, 0), New CSMath.XYZ(x + 100, 60, 0), New CSMath.XYZ(x, 60, 0)}
            For k = 0 To 3
                doc.ModelSpace.Entities.Add(New Line() With {.StartPoint = corners(k), .EndPoint = corners((k + 1) Mod 4)})
            Next
            doc.ModelSpace.Entities.Add(New Circle() With {.Center = New CSMath.XYZ(x + 50, 30, 0), .Radius = 10})
            doc.ModelSpace.Entities.Add(New MText() With {.Value = "PART_NAME=" & names(i) & "\PQUANTITY=" & (2 + i).ToString(CultureInfo.InvariantCulture) & "\PTHICKNESS=" & (5 + i).ToString(CultureInfo.InvariantCulture), .InsertPoint = New CSMath.XYZ(x + 10, 45, 0), .Height = 5})
        Next
        Return doc
    End Function

    Private Function Describe(d As DxfSorter.Drawing) As String
        Return String.Join(" ; ", d.Parts.Select(Function(p) $"{p.Name}|{p.Quantity}|{p.Thickness}|{p.EntityCount}|{p.Status}"))
    End Function

    Private Sub AssertParts(d As DxfSorter.Drawing, names As String(), what As String)
        If d.Parts.Count <> names.Length Then Throw New Exception($"{what}: detaile {d.Parts.Count}, oodati {names.Length} ({Describe(d)})")
        For i = 0 To names.Length - 1
            Dim p = d.Parts(i)
            If p.Name <> names(i) OrElse p.Quantity <> 2 + i OrElse p.Thickness <> (5 + i).ToString(CultureInfo.InvariantCulture) OrElse p.EntityCount <> 5 OrElse p.Status <> "Valmis" Then
                Throw New Exception($"{what}: detail {i + 1} on {p.Name}|{p.Quantity}|{p.Thickness}|{p.EntityCount}|{p.Status}, oodati {names(i)}|{2 + i}|{5 + i}|5|Valmis")
            End If
        Next
    End Sub

    ' Sama dokument DWG-na ja ASCII DXF-ina: detailid, kogused, paksused, objektid ja eksport peavad ühtima.
    Private Sub SameAsDxf(version As ACadVersion, codePage As String, names As String())
        Dim stem = Path.Combine(temp, $"same-{version}-{codePage}")
        Dim doc = BuildDocument(version, codePage, names)
        WriteDwg(stem & ".dwg", doc)
        DxfWriter.Write(stem & ".dxf", doc, False)
        Dim dxf As New DxfSorter.Drawing(stem & ".dxf")
        AssertParts(dxf, names, "ASCII DXF")
        Dim dwg = LoadDwg(stem & ".dwg")
        AssertParts(dwg, names, "DWG")
        If Describe(dwg) <> Describe(dxf) Then Throw New Exception("DWG ja DXF tulemus erineb: " & Describe(dwg) & " <> " & Describe(dxf))
        Dim files = dwg.Export(Path.Combine(temp, $"out-{version}-{codePage}"), "", True)
        If files.Count <> names.Length Then Throw New Exception("DWG eksport andis " & files.Count & " faili")
        For i = 0 To names.Length - 1
            Dim reopened = netDxf.DxfDocument.Load(files(i))
            If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 6 Then Throw New Exception("Eksporditud fail peab sisaldama 5 objekti ja infoteksti")
            Dim expectedName = names(i)
            If Not reopened.Entities.MTexts.Any(Function(t) t.Value.Contains(expectedName)) Then Throw New Exception("Infotekst peab väljundis nime " & expectedName & " sisaldama")
        Next
    End Sub

    Private Sub PositionTableDwg()
        Dim doc As New CadDocument()
        doc.Header.Version = ACadVersion.AC1024
        For Each name In {"TABLE", "FRAME", "CUT", "INFO"}
            doc.Layers.Add(New Layer(name))
        Next
        Dim mspace = doc.ModelSpace
        mspace.Entities.Add(New Line() With {.Layer = doc.Layers("TABLE"), .StartPoint = New CSMath.XYZ(-10, -1000, 0), .EndPoint = New CSMath.XYZ(-10, 200, 0)})
        mspace.Entities.Add(New Line() With {.Layer = doc.Layers("TABLE"), .StartPoint = New CSMath.XYZ(110, -1000, 0), .EndPoint = New CSMath.XYZ(110, 200, 0)})
        mspace.Entities.Add(Rectangle(doc.Layers("FRAME"), 0, 0, 100, 80))
        mspace.Entities.Add(Rectangle(doc.Layers("CUT"), 20, 20, 50, 50))
        mspace.Entities.Add(New Circle() With {.Layer = doc.Layers("CUT"), .Center = New CSMath.XYZ(35, 35, 0), .Radius = 5})
        mspace.Entities.Add(New TextEntity() With {.Layer = doc.Layers("INFO"), .InsertPoint = New CSMath.XYZ(10, 70, 0), .Height = 2.5, .Value = "Поз.2 - 4шт."})
        mspace.Entities.Add(New TextEntity() With {.Layer = doc.Layers("TABLE"), .InsertPoint = New CSMath.XYZ(10, 100, 0), .Height = 2.5, .Value = "S=10"})
        doc.Header.CodePage = "ansi_1251"
        Dim dwgPath = Path.Combine(temp, "position.dwg")
        WriteDwg(dwgPath, doc)
        Dim d = LoadDwg(dwgPath)
        If d.Parts.Count <> 1 OrElse d.Parts(0).Name <> "2" OrElse d.Parts(0).Quantity <> 4 OrElse d.Parts(0).Thickness <> "10" OrElse d.Parts(0).Status <> "Valmis" Then Throw New Exception("Positsioonitabel DWG-s: " & Describe(d))
    End Sub

    Private Function Rectangle(layer As Layer, x0 As Double, y0 As Double, x1 As Double, y1 As Double) As LwPolyline
        Dim result As New LwPolyline() With {.Layer = layer, .Flags = LwPolylineFlags.Closed}
        For Each corner In {New CSMath.XY(x0, y0), New CSMath.XY(x1, y0), New CSMath.XY(x1, y1), New CSMath.XY(x0, y1)}
            result.Vertices.Add(New LwPolyline.Vertex(corner))
        Next
        Return result
    End Function

    ' Paberiruumis on jooned ja tiitelblokk: need ei kuulu detailidele (J5: jäetakse vahele hoiatusega).
    Private Sub PaperSpaceInDwg()
        Dim doc = BuildDocument(ACadVersion.AC1032, "ansi_1252", {"Model-1", "Model-2"})
        For k = 0 To 3
            doc.PaperSpace.Entities.Add(New Line() With {.StartPoint = New CSMath.XYZ(1000 + k, 0, 0), .EndPoint = New CSMath.XYZ(1100, 60, 0)})
        Next
        doc.PaperSpace.Entities.Add(New MText() With {.Value = "Tiitelblokk", .InsertPoint = New CSMath.XYZ(1010, 45, 0), .Height = 5})
        Dim stem = Path.Combine(temp, "paper")
        WriteDwg(stem & ".dwg", doc)
        DxfWriter.Write(stem & ".dxf", doc, False)
        For Each d In {New DxfSorter.Drawing(stem & ".dxf"), LoadDwg(stem & ".dwg")}
            AssertParts(d, {"Model-1", "Model-2"}, "paberiruumiga joonis")
            If d.Warnings.Any(Function(w) w.Contains("sidumata")) Then Throw New Exception("Paberiruumi objektid ei tohi anda sidumata geomeetria hoiatust: " & String.Join(" | ", d.Warnings))
        Next
    End Sub

    ' DWG .dxf nimega: peaaken tunneb selle sisu järgi (Drawing.IsDwgFile) ja teisendab; eraldaja ise annab selge teate, mitte grupikoodi vea.
    Private Sub DwgNamedDxf()
        Dim stem = Path.Combine(temp, "ext")
        WriteDwg(stem & ".dwg", BuildDocument(ACadVersion.AC1024, "ansi_1252", {"Ext-1"}))
        File.Copy(stem & ".dwg", stem & "-dwg.dxf")
        If Not DxfSorter.Drawing.IsDwgFile(stem & "-dwg.dxf") Then Throw New Exception(".dxf nimega DWG peab tuvastuma sisu järgi")
        If DxfSorter.Drawing.IsDwgFile(Path.Combine(temp, "same-AC1032-ansi_1252.dxf")) Then Throw New Exception("ASCII DXF ei ole DWG")
        Try
            Dim unused As New DxfSorter.Drawing(stem & "-dwg.dxf")
            Throw New Exception("Eraldaja ei loe DWG-d otse")
        Catch ex As InvalidDataException When ex.Message.Contains("DWG-joonis") AndAlso ex.Message.Contains("Ava CAD-fail")
        End Try
        AssertParts(LoadDwg(stem & "-dwg.dxf"), {"Ext-1"}, "DWG .dxf laiendiga")
    End Sub

    ' SPLINE ainult sobituspunktidega (nii salvestavad seda mõned CAD-programmid): netDxf ei suuda seda lugeda.
    Private Function FitSpline(x As Double, y As Double) As Spline
        Dim result As New Spline() With {.Degree = 3}
        For k = 0 To 4
            result.FitPoints.Add(New CSMath.XYZ(x + k * 5, y + (k Mod 2) * 4, 0))
        Next
        Return result
    End Function

    Private Sub UnsupportedInDwg()
        Dim doc = BuildDocument(ACadVersion.AC1032, "ansi_1252", {"Ellipse-1", "Fine-2"})
        doc.ModelSpace.Entities.Add(New Ellipse() With {.Center = New CSMath.XYZ(30, 20, 0), .MajorAxisEndPoint = New CSMath.XYZ(10, 0, 0), .RadiusRatio = 0.5, .StartParameter = 0, .EndParameter = 2 * Math.PI})
        Dim stem = Path.Combine(temp, "unsupported")
        WriteDwg(stem & ".dwg", doc)
        Dim d = LoadDwg(stem & ".dwg")
        If d.Parts.Count <> 2 OrElse d.Parts(0).Status = "Valmis" OrElse Not d.Parts(0).Status.Contains("ELLIPSE") OrElse d.Parts(1).Status <> "Valmis" Then Throw New Exception("ELLIPSE detaili kastis peab andma vea ainult esimesele detailile: " & Describe(d))
        Dim files = d.Export(Path.Combine(temp, "out-unsupported"), "", True)
        If files.Count <> 1 OrElse Path.GetFileName(files(0)) <> "Fine-2_3TK.dxf" Then Throw New Exception("Salvestuda peab ainult teine detail: " & String.Join(", ", files.Select(Function(f) Path.GetFileName(f))))
    End Sub

    Private Sub NarrowedCadSource()
        Dim doc = BuildDocument(ACadVersion.AC1032, "ansi_1252", {"Narrow-1", "Narrow-2"})
        doc.ModelSpace.Entities.Add(FitSpline(5000, 0))
        Dim stem = Path.Combine(temp, "narrow")
        DxfWriter.Write(stem & ".dxf", doc, False)
        Dim d As New DxfSorter.Drawing(stem & ".dxf")
        AssertParts(d, {"Narrow-1", "Narrow-2"}, "SPLINE detailide kõrval")
        If Not d.Warnings.Any(Function(w) w.Contains("SPLINE")) Then Throw New Exception("Detailidest väljas olev SPLINE peab andma hoiatuse: " & String.Join(" | ", d.Warnings))
        Dim files = d.Export(Path.Combine(temp, "out-narrow"), "", True)
        If files.Count <> 2 Then Throw New Exception("Salvestuda peab 2 faili, salvestus andis " & files.Count)
        For Each f In files
            Dim reopened = netDxf.DxfDocument.Load(f)
            If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 6 Then Throw New Exception("Salvestatud fail peab sisaldama 5 objekti ja infoteksti: " & f)
        Next
    End Sub

    ' Nimi, $DWGCODEPAGE väärtus ja koodilehe number: nimed on AutoCADi omad (ANSI_nnn, DOSnnn, BIG5, GB2312, KSC5601, 8859_n jt).
    Private Function LegacyPages() As (String, Integer, String)()
        Return {("ANSI_1250", 1250, "Łódź-ą1"), ("ANSI_1251", 1251, "Деталь-1"), ("ANSI_1253", 1253, "Πλάκα-1"), ("ANSI_1254", 1254, "Şaft-ğ1"),
                ("ANSI_1255", 1255, "חלק-1"), ("ANSI_1256", 1256, "قطعة-1"), ("ANSI_1257", 1257, "Šaht-ž1"), ("ANSI_1258", 1258, "Tám-ơ1"),
                ("ANSI_874", 874, "ชิ้นงาน-1"), ("ANSI_932", 932, "部品-ソ表1"), ("ANSI_936", 936, "零件-1"), ("ANSI_949", 949, "부품-1"), ("ANSI_950", 950, "鋼板-1"),
                ("DOS866", 866, "Деталь-1"), ("DOS437", 437, "ÇüéÅ-1"), ("DOS852", 852, "Łódź-ą1"), ("BIG5", 950, "鋼板-1"), ("GB2312", 936, "零件-1"), ("KSC5601", 949, "부품-1"),
                ("8859_5", 28595, "Деталь-1"), ("8859_2", 28592, "Łódź-ą1"), ("ISO8859-15", 28605, "Õäöü€-1"), ("MACINTOSH", 10000, "Õäöü-1")}
    End Function

    ' ACadSharp kirjutab R2004 DXF-i; ASCII-märgendiga kirjutatud nimi ja koodilehe väärtus asendatakse soovitud koodilehe baitidega.
    Private Function LegacyDxf(pageName As String, pageNumber As Integer, name As String) As Byte()
        Dim stem = Path.Combine(temp, "legacy-" & Guid.NewGuid().ToString("N").Substring(0, 8))
        DxfWriter.Write(stem & ".dxf", BuildDocument(ACadVersion.AC1018, "ansi_1252", {"ZQXNAMEZQX"}), False)
        Dim text = Encoding.GetEncoding(1252).GetString(File.ReadAllBytes(stem & ".dxf"))
        Dim marker = "$DWGCODEPAGE" & vbCrLf & "  3" & vbCrLf & "ansi_1252"
        If Not text.Contains(marker) Then Throw New Exception("ACadSharp ei kirjutanud $DWGCODEPAGE väärtust ansi_1252")
        If Not text.Contains("ZQXNAMEZQX") Then Throw New Exception("Nime märget ei leitud")
        text = text.Replace(marker, "$DWGCODEPAGE" & vbCrLf & "  3" & vbCrLf & pageName).Replace("ZQXNAMEZQX", name)
        Return Encoding.GetEncoding(pageNumber).GetBytes(text)
    End Function

    Private Sub LegacyPageExport(pageName As String, pageNumber As Integer, name As String)
        Dim source = WriteFile("legacy-" & pageName & ".dxf", LegacyDxf(pageName, pageNumber, name))
        Dim d As New DxfSorter.Drawing(source)
        If d.Parts.Count <> 1 OrElse d.Parts(0).Name <> name OrElse d.Parts(0).Quantity <> 2 OrElse d.Parts(0).Thickness <> "5" OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 5 Then Throw New Exception("Detail peab tuvastuma nimega " & name & ": " & Describe(d))
        If d.Warnings.Count <> 0 Then Throw New Exception("Hoiatust ei tohi olla: " & d.Warnings(0))
        Dim files = d.Export(Path.Combine(temp, "out-legacy-" & pageName), "", True)
        If files.Count <> 1 OrElse Path.GetFileName(files(0)) <> name & "_2TK.dxf" Then Throw New Exception("Failinimi on vale: " & String.Join(", ", files.Select(Function(f) Path.GetFileName(f))))
        Dim reopened = netDxf.DxfDocument.Load(files(0))
        If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 6 Then Throw New Exception("Salvestatud fail peab sisaldama 5 objekti ja infoteksti")
        If Not reopened.Entities.MTexts.Any(Function(t) t.Value.Contains(name)) Then Throw New Exception("Infotekst peab väljundis nime " & name & " sisaldama")
    End Sub

    Private Sub BinaryFromWriter(version As ACadVersion, codePage As String, names As String())
        Dim stem = Path.Combine(temp, $"bin-{version}-{codePage}")
        Dim doc = BuildDocument(version, codePage, names)
        DxfWriter.Write(stem & ".dxf", doc, False)
        DxfWriter.Write(stem & "-b.dxf", doc, True)
        If Not Encoding.ASCII.GetString(File.ReadAllBytes(stem & "-b.dxf"), 0, 18).StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal) Then Throw New Exception("Kirjutaja ei teinud binaarset DXF-i")
        Dim ascii As New DxfSorter.Drawing(stem & ".dxf")
        Dim binary As New DxfSorter.Drawing(stem & "-b.dxf")
        AssertParts(binary, names, "binaarne DXF")
        If Describe(binary) <> Describe(ascii) Then Throw New Exception("Binaarne ja ASCII DXF erinevad: " & Describe(binary) & " <> " & Describe(ascii))
        Dim files = binary.Export(Path.Combine(temp, $"out-bin-{version}-{codePage}"), "", True)
        If files.Count <> names.Length Then Throw New Exception("Binaarse DXF eksport andis " & files.Count & " faili")
    End Sub

    ' Binaarne DXF peaakna teel: ettevalmistuse vajaduse kontroll ja siltide otsing loevad sama sisu nagu eraldaja.
    Private Sub BinaryMainWindowRoute()
        Dim stem = Path.Combine(temp, "route")
        DxfWriter.Write(stem & "-b.dxf", BuildDocument(ACadVersion.AC1032, "ansi_1252", {"Route-1", "Route-2"}), True)
        If DxfSorter.DxfPreparation.NeedsPreparationForExtraction(stem & "-b.dxf") Then Throw New Exception("Binaarne DXF lihtsate detailidega ei vaja CAD-ettevalmistust")
        If Not DxfSorter.Drawing.HasDetailLabels(stem & "-b.dxf") Then Throw New Exception("Binaarse DXF-i PART_NAME sildid peavad leiduma")
        AssertParts(New DxfSorter.Drawing(stem & "-b.dxf"), {"Route-1", "Route-2"}, "binaarne DXF peaakna teel")
    End Sub

    ' Tüübitud grupid: Short = 16 bitti, Integer = 32 bitti, Long = 64 bitti, Double, Boolean = 1 bait, Byte() = andmeplokk, String.
    Private Function HandMadeTags(label As String) As List(Of KeyValuePair(Of Integer, Object))
        Dim result As New List(Of KeyValuePair(Of Integer, Object))
        Dim add = Sub(code As Integer, value As Object) result.Add(New KeyValuePair(Of Integer, Object)(code, value))
        add(999, "kasitsi tehtud binaarne DXF")
        add(0, "SECTION") : add(2, "HEADER")
        add(9, "$ACADVER") : add(1, "AC1015")
        add(9, "$DWGCODEPAGE") : add(3, "ANSI_1251")
        add(9, "$INSBASE") : add(10, 0.0) : add(20, 0.0) : add(30, 0.0)
        add(0, "ENDSEC")
        add(0, "SECTION") : add(2, "ENTITIES")
        Dim corners = {(0.0, 0.0), (100.0, 0.0), (100.0, 100.0), (0.0, 100.0)}
        For k = 0 To 3
            add(0, "LINE") : add(5, (&H100 + k).ToString("X", CultureInfo.InvariantCulture)) : add(330, "1F")
            add(100, "AcDbEntity") : add(8, "CUT") : add(62, CShort(7)) : add(370, CShort(-1))
            add(100, "AcDbLine")
            add(10, corners(k).Item1) : add(20, corners(k).Item2) : add(30, 0.0)
            add(11, corners((k + 1) Mod 4).Item1) : add(21, corners((k + 1) Mod 4).Item2) : add(31, 0.0)
            add(210, 0.0) : add(220, 0.0) : add(230, 1.0)
            ' laiendandmed: 255-laiendusega grupikood R12 vormingus, andmeplokk, 16/32 bitti, reaalarv
            add(1001, "TESTAPP") : add(1000, "tekst") : add(1004, New Byte() {1, 2, 3, 250}) : add(1040, 0.00000015) : add(1070, CShort(-5)) : add(1071, 70000)
        Next
        add(0, "CIRCLE") : add(5, "200") : add(8, "CUT") : add(10, 75.0) : add(20, 75.0) : add(30, 0.0) : add(40, 5.0)
        add(0, "LWPOLYLINE") : add(5, "201") : add(8, "CUT") : add(100, "AcDbPolyline") : add(90, 3) : add(70, CShort(1))
        add(43, 0.0) : add(10, 200.0) : add(20, 0.0) : add(10, 210.0) : add(20, 0.0) : add(10, 210.0) : add(20, 10.0) : add(290, True) : add(160, 123456789012L)
        add(0, "MTEXT") : add(5, "202") : add(8, "INFO") : add(10, 20.0) : add(20, 20.0) : add(30, 0.0) : add(40, 2.5) : add(71, CShort(1)) : add(1, label) : add(310, New Byte() {9, 8, 7})
        add(0, "ENDSEC") : add(0, "EOF")
        Return result
    End Function

    Private Function AsciiOf(tags As List(Of KeyValuePair(Of Integer, Object)), encoding As Encoding) As Byte()
        Dim text As New StringBuilder()
        For Each tag In tags
            text.Append(tag.Key.ToString(CultureInfo.InvariantCulture).PadLeft(3)).Append(vbCrLf)
            Select Case tag.Value.GetType()
                Case GetType(Double) : text.Append(DirectCast(tag.Value, Double).ToString("R", CultureInfo.InvariantCulture))
                Case GetType(Boolean) : text.Append(If(DirectCast(tag.Value, Boolean), "1", "0"))
                Case GetType(Byte()) : text.Append(Convert.ToHexString(DirectCast(tag.Value, Byte())))
                Case Else : text.Append(Convert.ToString(tag.Value, CultureInfo.InvariantCulture))
            End Select
            text.Append(vbCrLf)
        Next
        Return encoding.GetBytes(text.ToString())
    End Function

    Private Function BinaryOf(tags As List(Of KeyValuePair(Of Integer, Object)), encoding As Encoding, wideCodes As Boolean) As Byte()
        Using stream As New MemoryStream()
            Dim header = Encoding.ASCII.GetBytes("AutoCAD Binary DXF" & vbCrLf)
            stream.Write(header, 0, header.Length) : stream.WriteByte(26) : stream.WriteByte(0)
            For Each tag In tags
                If wideCodes Then
                    stream.Write(BitConverter.GetBytes(CUShort(tag.Key)), 0, 2)
                ElseIf tag.Key >= 255 Then
                    stream.WriteByte(255) : stream.Write(BitConverter.GetBytes(CUShort(tag.Key)), 0, 2)
                Else
                    stream.WriteByte(CByte(tag.Key))
                End If
                Dim bytes As Byte()
                Select Case tag.Value.GetType()
                    Case GetType(Double) : bytes = BitConverter.GetBytes(DirectCast(tag.Value, Double))
                    Case GetType(Short) : bytes = BitConverter.GetBytes(DirectCast(tag.Value, Short))
                    Case GetType(Integer) : bytes = BitConverter.GetBytes(DirectCast(tag.Value, Integer))
                    Case GetType(Long) : bytes = BitConverter.GetBytes(DirectCast(tag.Value, Long))
                    Case GetType(Boolean) : bytes = New Byte() {If(DirectCast(tag.Value, Boolean), CByte(1), CByte(0))}
                    Case GetType(Byte()) : bytes = New Byte() {CByte(DirectCast(tag.Value, Byte()).Length)}.Concat(DirectCast(tag.Value, Byte())).ToArray()
                    Case Else : bytes = encoding.GetBytes(Convert.ToString(tag.Value, CultureInfo.InvariantCulture)).Concat(New Byte() {0}).ToArray()
                End Select
                stream.Write(bytes, 0, bytes.Length)
            Next
            Return stream.ToArray()
        End Using
    End Function

    ' Sama sisu ASCII ja binaarsena (koodileht 1251, kirillitsa) peab andma sama detaili. Binaarne tekst jääb koodilehe baitideks.
    Private Sub HandMadeBinary(wideCodes As Boolean)
        Dim cp1251 = Encoding.GetEncoding(1251)
        Dim tags = HandMadeTags("PART_NAME=Деталь-1\PQUANTITY=3\PTHICKNESS=8")
        Dim ascii As New DxfSorter.Drawing(WriteFile("hand-ascii.dxf", AsciiOf(tags, cp1251)))
        Dim binary As New DxfSorter.Drawing(WriteFile(If(wideCodes, "hand-wide.dxf", "hand-r12.dxf"), BinaryOf(tags, cp1251, wideCodes)))
        If binary.Parts.Count <> 1 OrElse binary.Parts(0).Name <> "Деталь-1" OrElse binary.Parts(0).Quantity <> 3 OrElse binary.Parts(0).Thickness <> "8" OrElse binary.Parts(0).Status <> "Valmis" Then Throw New Exception("Binaarne DXF: " & Describe(binary))
        If binary.Parts(0).EntityCount <> 5 Then Throw New Exception("Binaarne DXF: objekte " & binary.Parts(0).EntityCount & ", oodati 5 (4 LINE + CIRCLE; LWPOLYLINE jääb detaili kastist välja)")
        If Describe(binary) <> Describe(ascii) Then Throw New Exception("Binaarne ja ASCII erinevad: " & Describe(binary) & " <> " & Describe(ascii))
    End Sub

    Private Sub TruncatedBinary()
        Dim bytes = BinaryOf(HandMadeTags("PART_NAME=Cut\PQUANTITY=1\PTHICKNESS=5"), Encoding.ASCII, True)
        For Each keep In {30, bytes.Length \ 2, bytes.Length - 5}
            Dim file1 = WriteFile("cut-binary.dxf", bytes.Take(keep).ToArray())
            Try
                Dim unused As New DxfSorter.Drawing(file1)
                Throw New Exception($"Kärbitud binaarne DXF ({keep} baiti) peab tagasi lükkuma")
            Catch ex As InvalidDataException When ex.Message.Contains("Binaarne DXF")
            End Try
        Next
    End Sub

    Private Function WriteFile(name As String, bytes As Byte()) As String
        Dim file1 = Path.Combine(temp, name)
        File.WriteAllBytes(file1, bytes)
        Return file1
    End Function
End Module
