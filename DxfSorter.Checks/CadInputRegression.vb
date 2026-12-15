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
            Check("DWG: 3DFACE ja MLINE jäävad DXF-i ja annavad detaili kastis vea nagu ASCII DXF; range teisendus lükkab tagasi", AddressOf KeptGeometryInDwg)
            Check("DWG: mõõdud, abijooned ja muud lõikesse mitte minevad objektid jäetakse välja ja loendatakse; detail jääb kehtivaks", AddressOf NonCuttingInDwg)
            Check("DWG: DXF-i mittekirjutatav objekt (MESH) jäetakse välja, antakse eraldi loendina ja hoiatus nimetab seda", AddressOf UncertainInDwg)
            Check("DWG: ebaõnnestunud teisendus ei anna väljajäetute loendit", AddressOf NoSkippedListOnFailure)
            Check("DWG: ACadSharp kirjutaja otse (kahjutud lugemisteated) = ASCII DXF; teisendus, eraldaja ja puhastaja", AddressOf HarmlessNoticesEndToEnd)
            Check("DWG: puuduv reaktor ei lükka teisendust, eraldajat ega puhastajat tagasi", AddressOf MissingReactorDwg)
            Check("DwgNotices.IsHarmless: kõik üksteist reeglit (ka AutoCAD 2018+ mittegraafilised objektid, XRECORD-i viide, topelt VPORT, pikk APPID ja selle XDATA), positiivsed ja negatiivsed näited", AddressOf HarmlessNoticeRules)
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
            Check("binaarne DXF peaakna teel: diagnostika ei viska, INSERT tuvastatakse ja detaili kastis avab ettevalmistuse", AddressOf BinaryPreparationChecks)
            Check("ainult ENTITIES-sektsiooniga ja R12 DXF peaakna teel: sildid leiab eraldaja", AddressOf MinimalDxfMainWindowRoute)
        Finally
            Directory.Delete(temp, True)
        End Try
        If failures.Count > 0 Then Throw New Exception("DWG, binaarse DXF ja koodilehtede kontrollid ebaõnnestusid (" & failures.Count & "):" & vbLf & String.Join(vbLf, failures))
        Console.WriteLine("PASS: DWG (AC1018 ANSI_1250-1257, AC1024, AC1027, AC1032) NativeDwgConversioni kaudu ja binaarne DXF annavad sama tulemuse mis ASCII DXF; koodilehed (1250-1258, 874, 932, 936, 949, 950, DOS866, BIG5, GB2312, KSC5601, JOHAB jt) suunatakse peaaknas eraldajasse, loevad nimed ja salvestavad; .dxf nimega DWG tuvastatakse sisu järgi; ainult ENTITIES-sektsiooniga ja R12 DXF jõuavad peaaknas eraldajasse.")
    End Sub

    Private Sub Check(name As String, test As Action)
        Try
            test()
        Catch ex As Exception
            failures.Add("  - " & name & ": " & ex.GetType().Name & ": " & ex.Message.Split(ChrW(10))(0))
        End Try
    End Sub

    ' DWG nagu CAD-programmi salvestatud, ilma lugemisteadeteta. ACadSharp 3.8.0 uus CadDocument kirjutab tabelistiili tühja
    ' tekstistiili viitega; see annab lugemisel kahjutu teate (DwgNotices), mille NativeDwgConversion jätab vahele, aga mida see
    ' kirjutaja-tee (WriteDwgDirect) tahtlikult kasutab. Siin käib dokument läbi netDxf-i (nagu NativeDwgRegression.vb-s), et
    ' fikstuurid oleksid puhtad ja iga juhtum kontrolliks ainult oma asja:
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

    ' DWG ACadSharp-i kirjutajaga otse, ilma netDxf-i releeta: lugemisel tulevad kahjutud TextStyle/TableStyle+CellStyle teated,
    ' mida NativeDwgConversion ja puhastaja peavad vahele jätma (relee-fikstuurid ei anna ühtegi teadet, seega ei kata nad seda
    ' filtrit). Kirjutaja enda teated (nt "Region ei ole kirjutatav") ei huvita.
    Private Sub WriteDwgDirect(dwgPath As String, doc As CadDocument)
        DwgWriter.Write(dwgPath, doc, Nothing, Sub(sender As Object, entry As NotificationEventArgs)
                                               End Sub)
    End Sub

    ' DWG läheb sama teed mis peaaknas: NativeDwgConversion.TryConvertForExtraction teisendab DXF-iks ja eraldaja loeb selle.
    Private Function LoadDwg(dwgPath As String) As DxfSorter.Drawing
        Dim skipped As String = Nothing
        Return LoadDwg(dwgPath, skipped)
    End Function

    Private Function LoadDwg(dwgPath As String, ByRef skipped As String) As DxfSorter.Drawing
        Dim geometry As String = Nothing
        Return LoadDwg(dwgPath, skipped, geometry)
    End Function

    Private Function LoadDwg(dwgPath As String, ByRef skipped As String, ByRef skippedGeometry As String) As DxfSorter.Drawing
        Return New DxfSorter.Drawing(ConvertDwg(dwgPath, skipped, skippedGeometry, Nothing))
    End Function

    ' Teisendus nagu peaaknas; report kogub ACadSharp-i teated (sh kahjutud), et kontroll näeks, et filtri haru tõesti jooksis.
    Private Function ConvertDwg(dwgPath As String, ByRef skipped As String, ByRef skippedGeometry As String, report As List(Of String)) As String
        Dim output = Path.Combine(temp, Path.GetFileNameWithoutExtension(dwgPath) & "-" & Guid.NewGuid().ToString("N").Substring(0, 8) & ".dxf")
        Dim reason As String = Nothing, callback As Action(Of String) = Nothing
        If report IsNot Nothing Then callback = Sub(message) report.Add(message)
        If Not DxfSorter.NativeDwgConversion.TryConvertForExtraction(dwgPath, output, reason, skipped, skippedGeometry, callback) Then Throw New Exception("DWG teisendus ebaõnnestus: " & reason)
        Return output
    End Function

    ' Kaks 100 x 60 detaili (Box-1 x 0..100, Box-2 x 200..300) ja üks lisaobjekt esimese detaili kastis.
    Private Function BoxDocument(extra As ACadSharp.Entities.Entity) As CadDocument
        Dim doc = BuildDocument(ACadVersion.AC1032, "ansi_1252", {"Box-1", "Box-2"})
        doc.ModelSpace.Entities.Add(extra)
        Return doc
    End Function

    ' Tavaline teisendus (CAD-import) lükkab selle liigi tagasi ja nimetab seda põhjuses.
    Private Sub AssertStrictRejects(dwgPath As String, kind As String)
        Dim reason As String = Nothing
        If DxfSorter.NativeDwgConversion.TryConvert(dwgPath, dwgPath & "-strict.dxf", reason) OrElse reason Is Nothing OrElse Not reason.Contains(kind) Then Throw New Exception(kind & ": tavaline DWG teisendus peab faili tagasi lükkama ja liiki nimetama, põhjus: " & reason)
    End Sub

    ' Geomeetriat kandev objekt, mida ACadSharp kirjutab DXF-i ja loeb tagasi (3DFACE, MLINE), jääb DXF-i: eraldaja otsustab ise,
    ' seega sama joonis annab DWG-na ja ASCII DXF-ina sama tulemuse (J5: detaili kastis olev toetamata objekt annab detailile vea).
    ' Enne seda jäeti see vaikselt välja ja detail jäi "Valmis".
    Private Sub KeptGeometryInDwg()
        Dim kinds As New Dictionary(Of String, ACadSharp.Entities.Entity) From {
            {"3DFACE", New Face3D With {.FirstCorner = New CSMath.XYZ(10, 10, 0), .SecondCorner = New CSMath.XYZ(20, 10, 0), .ThirdCorner = New CSMath.XYZ(20, 20, 5), .FourthCorner = New CSMath.XYZ(10, 20, 5)}},
            {"MLINE", New MLine With {.StartPoint = New CSMath.XYZ(10, 10, 0)}}}
        For Each kind In kinds
            Dim doc = BoxDocument(kind.Value)
            Dim stem = Path.Combine(temp, "kept-" & kind.Key)
            WriteDwgDirect(stem & ".dwg", doc)
            DxfWriter.Write(stem & ".dxf", doc, False)
            AssertStrictRejects(stem & ".dwg", kind.Key)
            Dim skipped As String = Nothing, geometry As String = Nothing
            Dim converted = ConvertDwg(stem & ".dwg", skipped, geometry, Nothing)
            If skipped IsNot Nothing OrElse geometry IsNot Nothing Then Throw New Exception(kind.Key & " peab DXF-i jääma, väljajäetuks loendati " & skipped & " / " & geometry)
            ' Peaaken kontrollib teisendatud faili siltide otsingu ja ettevalmistuse vajadusega: sama mis ASCII DXF-il.
            If Not DxfSorter.Drawing.HasDetailLabels(converted) Then Throw New Exception(kind.Key & ": peaaken peab teisendatud DWG-st sildid leidma")
            If DxfSorter.DxfPreparation.NeedsPreparationForExtraction(converted) <> DxfSorter.DxfPreparation.NeedsPreparationForExtraction(stem & ".dxf") Then Throw New Exception(kind.Key & ": ettevalmistuse vajadus peab DWG-l ja DXF-il ühtima")
            Dim dwg As New DxfSorter.Drawing(converted)
            Dim dxf As New DxfSorter.Drawing(stem & ".dxf")
            If Describe(dwg) <> Describe(dxf) OrElse String.Join(" | ", dwg.Warnings) <> String.Join(" | ", dxf.Warnings) Then Throw New Exception(kind.Key & ": DWG ja DXF tulemus erineb: " & Describe(dwg) & " <> " & Describe(dxf))
            If dwg.Parts.Count <> 2 OrElse dwg.Parts(0).Status = "Valmis" OrElse Not dwg.Parts(0).Status.Contains(kind.Key) OrElse dwg.Parts(1).Status <> "Valmis" Then Throw New Exception(kind.Key & " esimese detaili kastis peab andma vea ainult sellele detailile: " & Describe(dwg))
        Next
    End Sub

    ' Objekt, mis ei lähe lõikesse (mõõt, abijoon, kattemask, tolerants), jäetakse DXF-ist välja ja loendatakse; see ei tee detaili vigaseks
    ' ja hoiatus ei nõua kasutaja otsust (skippedGeometry on Nothing).
    Private Sub NonCuttingInDwg()
        Dim mask As New Wipeout() With {.InsertPoint = New CSMath.XYZ(10, 10, 0)}
        For Each corner In {New CSMath.XY(0, 0), New CSMath.XY(10, 0), New CSMath.XY(10, 10), New CSMath.XY(0, 0)}
            mask.ClipBoundaryVertices.Add(corner)
        Next
        Dim entities As ACadSharp.Entities.Entity() = {
            New DimensionArc() With {.Center = New CSMath.XYZ(30, 30, 0), .FirstPoint = New CSMath.XYZ(50, 30, 0), .SecondPoint = New CSMath.XYZ(30, 50, 0)},
            New Ray() With {.StartPoint = New CSMath.XYZ(10, 10, 0), .Direction = New CSMath.XYZ(1, 0, 0)},
            New XLine() With {.FirstPoint = New CSMath.XYZ(10, 10, 0), .Direction = New CSMath.XYZ(1, 0, 0)},
            New Tolerance() With {.InsertionPoint = New CSMath.XYZ(10, 10, 0), .Text = "0.1"},
            mask}
        For Each entity In entities
            Dim kind = entity.ObjectName
            Dim stem = Path.Combine(temp, "noncutting-" & kind)
            WriteDwgDirect(stem & ".dwg", BoxDocument(entity))
            AssertStrictRejects(stem & ".dwg", kind)
            Dim skipped As String = Nothing, geometry As String = Nothing
            Dim dwg = LoadDwg(stem & ".dwg", skipped, geometry)
            If skipped <> "1 x " & kind OrElse geometry IsNot Nothing Then Throw New Exception(kind & ": väljajäetud peab olema '1 x " & kind & "' ilma lõikegeomeetria loendita, sai " & skipped & " / " & geometry)
            AssertParts(dwg, {"Box-1", "Box-2"}, kind & " detaili kastis")
            If DxfSorter.NativeDwgConversion.DescribeSkipped(skipped, geometry) <> "Detailide eraldamiseks jäeti DWG-st välja objektid, mis ei lähe lõikesse: 1 x " & kind & "." Then Throw New Exception(kind & ": hoiatuse tekst: " & DxfSorter.NativeDwgConversion.DescribeSkipped(skipped, geometry))
        Next
    End Sub

    ' Objekt, mida DXF-i ei saa kirjutada või netDxf ei loe (siin MESH; REGION, 3DSOLID ja BODY käituvad samamoodi, kuid ACadSharp ei
    ' kirjuta neid DWG-sse, seega fikstuuri ei saa teha), võib olla detaili kontuur või ava. Ta jäetakse välja, antakse eraldi loendina
    ' (peaaken küsib selle põhjal kasutajalt) ja hoiatus nimetab seda.
    ' Teadaolev piirang (E3, kavandi R8): eraldaja ei tea, et objekt oli detaili kastis, seega detail jääb "Valmis". Kui E3 toob selle
    ' vea detailile, muuda siin viimast kontrolli.
    Private Sub UncertainInDwg()
        Dim stem = Path.Combine(temp, "uncertain-mesh")
        WriteDwgDirect(stem & ".dwg", BoxDocument(New Mesh()))
        AssertStrictRejects(stem & ".dwg", "MESH")
        Dim skipped As String = Nothing, geometry As String = Nothing
        Dim dwg = LoadDwg(stem & ".dwg", skipped, geometry)
        If skipped <> "1 x MESH" OrElse geometry <> "1 x MESH" Then Throw New Exception("MESH peab olema loendatud nii kogu loendis kui lõikegeomeetria loendis, sai " & skipped & " / " & geometry)
        Dim text = DxfSorter.NativeDwgConversion.DescribeSkipped(skipped, geometry)
        If Not text.Contains("1 x MESH") OrElse Not text.Contains("kontuur või ava") OrElse Not text.Contains("kontrolli joonist") Then Throw New Exception("Hoiatus peab nimetama objekti ja ohtu: " & text)
        AssertParts(dwg, {"Box-1", "Box-2"}, "MESH detaili kastis (piirang: detail jääb kehtivaks)")
    End Sub

    ' Ebaõnnestunud teisendus ei jäta pooleli loendit: MESH loendatakse enne välisviite plokki, mis lükkab DWG tagasi.
    Private Sub NoSkippedListOnFailure()
        Dim doc = BoxDocument(New Mesh())
        Dim external As New ACadSharp.Tables.BlockRecord("External")
        external.BlockEntity.Flags = ACadSharp.Blocks.BlockTypeFlags.XRef
        doc.BlockRecords.Add(external)
        Dim stem = Path.Combine(temp, "failed-mesh")
        WriteDwgDirect(stem & ".dwg", doc)
        Dim skipped As String = "?", geometry As String = "?", reason As String = Nothing
        If DxfSorter.NativeDwgConversion.TryConvertForExtraction(stem & ".dwg", stem & "-failed.dxf", reason, skipped, geometry) Then Throw New Exception("Välisviitega DWG peab tagasi lükkuma")
        If reason Is Nothing OrElse Not reason.Contains("välist plokiviidet") Then Throw New Exception("Tagasilükkamise põhjus peab olema välisviide, sai: " & reason)
        If skipped IsNot Nothing OrElse geometry IsNot Nothing OrElse File.Exists(stem & "-failed.dxf") Then Throw New Exception("Ebaõnnestunud teisendus ei tohi jätta loendit ega faili: " & skipped & " / " & geometry & " / " & reason)
        If DxfSorter.NativeDwgConversion.DescribeSkipped(skipped, geometry) IsNot Nothing Then Throw New Exception("Ilma loendita ei tohi hoiatust olla")
    End Sub

    ' Otse kirjutatud DWG (kolm versiooni): ACadSharp annab kahjutu TextStyle/TableStyle+CellStyle teate. Teisendus (tavaline ja eraldamine),
    ' eraldaja ja puhastaja peavad selle vastu võtma ning tulemus peab võrduma ASCII DXF-iga.
    Private Sub HarmlessNoticesEndToEnd()
        For Each version In {ACadVersion.AC1018, ACadVersion.AC1024, ACadVersion.AC1032}
            Dim names = {"Direct-1", "Direct-2"}
            Dim doc = BuildDocument(version, "ansi_1252", names)
            AssertNoticesAccepted(Path.Combine(temp, "direct-" & version.ToString()), doc, names, "TextStyle table reference")
        Next
    End Sub

    ' Puuduv reaktor ("Reactor with handle N not found"): ACadSharp kirjutab reaktori käepideme objektile, mida ta DWG-sse ei kirjuta
    ' (Region ei ole kirjutatav), ja lugemisel on viide katkine. Puhastaja lükkas selle enne tagasi, nüüd mitte.
    Private Sub MissingReactorDwg()
        For Each version In {ACadVersion.AC1018, ACadVersion.AC1032}
            Dim names = {"React-1", "React-2"}
            Dim doc = BuildDocument(version, "ansi_1252", names)
            Dim unwritten As New ACadSharp.Entities.Region()
            doc.ModelSpace.Entities.Add(unwritten)
            doc.ModelSpace.Entities.OfType(Of Line)().First().AddReactor(unwritten)
            AssertNoticesAccepted(Path.Combine(temp, "reactor-" & version.ToString()), doc, names, "Reactor with handle")
        Next
    End Sub

    ' Kirjuta dokument otse, kontrolli et ACadSharp andis oodatud kahjutu teate (muidu ei jookse filtri haru ja kontroll oleks tühi),
    ' ja et tavaline teisendus, eraldamine ja puhastaja võtavad selle vastu.
    Private Sub AssertNoticesAccepted(stem As String, doc As CadDocument, names As String(), expectedNotice As String)
        WriteDwgDirect(stem & ".dwg", doc)
        Dim seenStrict As New List(Of String), reason As String = Nothing
        If Not DxfSorter.NativeDwgConversion.TryConvert(stem & ".dwg", stem & "-strict.dxf", reason, Sub(message) seenStrict.Add(message)) Then Throw New Exception("Tavaline teisendus lükkas kahjutu teate tõttu tagasi: " & reason)
        If Not seenStrict.Any(Function(message) message.Contains(expectedNotice)) Then Throw New Exception("ACadSharp ei andnud teadet '" & expectedNotice & "': kontroll ei kata filtrit. Teated: " & String.Join(" | ", seenStrict))
        Dim skipped As String = Nothing, geometry As String = Nothing, seen As New List(Of String)
        Dim dwg As New DxfSorter.Drawing(ConvertDwg(stem & ".dwg", skipped, geometry, seen))
        If Not seen.Any(Function(message) message.Contains(expectedNotice)) Then Throw New Exception("Eraldamise teisendus ei näinud teadet '" & expectedNotice & "'")
        If skipped IsNot Nothing OrElse geometry IsNot Nothing Then Throw New Exception("Kahjutu teade ei tohi midagi välja jätta: " & skipped & " / " & geometry)
        AssertParts(dwg, names, "otse kirjutatud DWG")
        Dim plain = stem & "-ascii.dxf"
        DxfWriter.Write(plain, BuildDocument(doc.Header.Version, "ansi_1252", names), False)
        If Describe(dwg) <> Describe(New DxfSorter.Drawing(plain)) Then Throw New Exception("DWG ja ASCII DXF tulemus erineb")
        Dim plan = DxfSorter.DrawingCleaner.Analyze(stem & ".dwg", New DxfSorter.CleaningOptions())
        If plan.KeptCount < 10 Then Throw New Exception("Puhastaja pidi otse kirjutatud DWG vastu võtma, säilitas " & plan.KeptCount & " objekti")
    End Sub

    ' Kuus reeglit, igaühel tõeline või tõelisele kujule vastav positiivne näide ja lähedane negatiivne: kitsad reeglid ei tohi laieneda
    ' geomeetriat mõjutavatele teadetele (nt tekstistiil TEXT-objektil, Region, tundmatu vaatestiil).
    Private Sub HarmlessNoticeRules()
        Dim harmless As String() = {
            "Reactor with handle 4A2 not found", "Reactor with handle 72 not found",
            "Unlisted object with DXF name RAPIDRTRENDERSETTINGS has been read as an UnknownNonGraphicalObject",
            "Unlisted object with DXF name MENTALRAYRENDERSETTINGS has been read as an UnknownNonGraphicalObject",
            "Unlisted object with DXF name ACDBDETAILVIEWSTYLE has been read as an UnknownNonGraphicalObject",
            "Unlisted object with DXF name ACDBSECTIONVIEWSTYLE has been read as an UnknownNonGraphicalObject",
            "ACadSharp.Tables.TextStyle table reference with handle:  | name:  not found for ACadSharp.Objects.TableStyle+CellStyle",
            "ACadSharp.Tables.TextStyle table reference with handle: 5F | name: Standard not found for ACadSharp.Objects.TableStyle+CellStyle",
            "Entity in SortEntitiesTable 3F not found in block entities",
            "ACadSharp.Objects.XRecord does not implement IDxfClassDefined",
            "ACadSharp.Entities.Hatch does not implement IDxfClassDefined",
            "Object not implemented : ACadSharp.Objects.DimensionAssociation",
            "Object not implemented : ACadSharp.Objects.VisualStyle",
            "Object not implemented : ACadSharp.Objects.Evaluations.EvaluationGraph",
            "Unlisted object with DXF name ACDBASSOCNETWORK has been read as an UnknownNonGraphicalObject",
            "Unlisted object with DXF name ACDB_BLOCKREPRESENTATION_DATA has been read as an UnknownNonGraphicalObject",
            "Unlisted object with DXF name BLOCKVISIBILITYPARAMETER has been read as an UnknownNonGraphicalObject",
            "Unlisted object with DXF name ACAD_EVALUATION_GRAPH has been read as an UnknownNonGraphicalObject",
            "XRecord reference not found 360|109", "XRecord reference not found 340|0", "XRecord reference not found 330|9651",
            "Duplicated entry with name L2 found in VPORT", "Duplicated entry with name *Active found in VPORT",
            "ACadSharp.Tables.AppId with name ACAD_DSTYLE_DIMANGULAR_EXTENSION is not valid for version AC1015.",
            "AppId in extended data with handle ACAD_DSTYLE_DIMFLIPARROW_WHICH_SYMBOL not found",
            "Unlisted object with DXF name TABLECONTENT has been read as an UnknownNonGraphicalObject",
            "Field 13540 not found for FieldList 13537", "Field 2A7 not found for FieldList 1F",
            "Entry not found AMGLAYCFG|131 for dictionary AMG|132", "Entry not found DWGSETTINGS|134 for dictionary AcMgSettings|135"}
        For Each message In harmless
            If Not DxfSorter.DwgNotices.IsHarmless(message) Then Throw New Exception("Kahjutu DWG teade: " & message)
        Next
        Dim harmful As String() = {
            "Could not read LINE", "", Nothing,
            "Reactor with handle 4A2 not found extra", "Reactor with handle  not found", "Reactor with handle xyz not found",
            "Unlisted object with DXF name LAYOUT has been read as an UnknownNonGraphicalObject",
            "Unlisted object with DXF name ACDBDETAILVIEWSTYLE has been read as an UnknownEntity",
            "ACadSharp.Tables.TextStyle table reference with handle: 5F | name: Standard not found for ACadSharp.Entities.TextEntity",
            "ACadSharp.Tables.DimensionStyle table reference with handle: 5F | name: Standard not found for ACadSharp.Objects.TableStyle+CellStyle",
            "Entity in SortEntitiesTable 3F is missing",
            "ACadSharp.Entities.Line does not implement IDxfClassDefined",
            "Object not implemented : ACadSharp.Entities.Region",
            "Unlisted object with DXF name ACDBASSOCNETWORK has been read as an UnknownEntity",
            "Unlisted object with DXF name BLOCK has been read as an UnknownNonGraphicalObject",
            "Entity type not implemented ACadSharp.Entities.Region",
            "XRecord reference not found", "XRecord reference not found 360|", "XRecord reference not found 360|109 extra",
            "Duplicated entry with name L2 found in LAYER", "Duplicated entry with name L2 found in BLOCK_RECORD",
            "ACadSharp.Tables.Layer with name X is not valid for version AC1015.", "ACadSharp.Tables.AppId with name A B is not valid for version AC1015.",
            "AppId in extended data with handle  not found", "Layer in extended data with handle X not found",
            "Unlisted object with DXF name TABLECONTENT has been read as an UnknownEntity",
            "Entry not found AMG|131 for dictionary", "Entry not found |131 for dictionary AMG|132", "Entry not found AMG|131 for dictionary AMG|132 extra",
            "Field  not found for FieldList 13537","Field 13540 not found for FieldList", "Entity 13540 not found for FieldList 13537"}
        For Each message In harmful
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
                ("8859_5", 28595, "Деталь-1"), ("8859_2", 28592, "Łódź-ą1"), ("ISO8859-15", 28605, "Õäöü€-1"), ("MACINTOSH", 10000, "Õäöü-1"), ("JOHAB", 1361, "부품-1")}
    End Function

    ' ACadSharp kirjutab R2004 DXF-i; ASCII-märgendiga kirjutatud nimi ja koodilehe väärtus asendatakse soovitud koodilehe baitidega.
    Private Function LegacyDxf(pageName As String, pageNumber As Integer, name As String) As Byte()
        Dim stem = Path.Combine(temp, "legacy-" & Guid.NewGuid().ToString("N").Substring(0, 8))
        DxfWriter.Write(stem & ".dxf", BuildDocument(ACadVersion.AC1018, "ansi_1252", {"ZQXNAMEZQX"}), False)
        Dim text = Encoding.GetEncoding(1252).GetString(File.ReadAllBytes(stem & ".dxf"))
        Dim lineEnd = If(text.Contains(vbCrLf), vbCrLf, vbLf)
        Dim marker = "$DWGCODEPAGE" & lineEnd & "  3" & lineEnd & "ansi_1252"
        If Not text.Contains(marker) Then Throw New Exception("ACadSharp ei kirjutanud $DWGCODEPAGE väärtust ansi_1252")
        If Not text.Contains("ZQXNAMEZQX") Then Throw New Exception("Nime märget ei leitud")
        text = text.Replace(marker, "$DWGCODEPAGE" & lineEnd & "  3" & lineEnd & pageName).Replace("ZQXNAMEZQX", name)
        Return Encoding.GetEncoding(pageNumber).GetBytes(text)
    End Function

    Private Sub LegacyPageExport(pageName As String, pageNumber As Integer, name As String)
        Dim source = WriteFile("legacy-" & pageName & ".dxf", LegacyDxf(pageName, pageNumber, name))
        ' Peaaken (LoadDrawing) suunab joonise eraldajasse siltide otsinguga (HasDetailLabels): see peab lugema iga koodilehte, mida eraldaja loeb.
        If Not DxfSorter.Drawing.HasDetailLabels(source) OrElse DxfSorter.DxfPreparation.NeedsPreparationForExtraction(source) Then Throw New Exception("Peaaken peab koodilehega " & pageName & " joonise suunama eraldajasse")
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

    ' Peaaken kutsub enne eraldajat DxfPreparation.Describe (logi diagnostika) ja NeedsPreparationForExtraction (CAD-ettevalmistus). Mõlemad
    ' peavad lugema binaarset DXF-i ASCII-ks teisendatuna nagu eraldaja: tekstina loetud binaarfail andis paaritu ridade arvu korral vale
    ' veakirje "DXF-i viimane kood/väärtus paar on poolik" ja INSERT jäi märkamata. Fikstuur valitakse nii, et tekstina loetuna on ridu paaritu arv.
    Private Sub BinaryPreparationChecks()
        For Each spec In {(Name:="far", X:=500.0, Y:=500.0, InBox:=False), (Name:="box", X:=50.0, Y:=50.0, InBox:=True)}
            Dim bytes As Byte() = Nothing
            ' Laiendandmete 1071 väärtus 10 annab baidi 0x0A (tekstina reavahetus), 11 mitte.
            For Each marker In {11, 10}
                bytes = BinaryOf(TagsWithInsert(spec.X, spec.Y, marker), Encoding.ASCII, True)
                If TextLineCount(bytes) Mod 2 = 1 Then Exit For
            Next
            If TextLineCount(bytes) Mod 2 = 0 Then Throw New Exception("Eeltingimus: tekstina loetud binaarfailis peab olema paaritu arv ridu")
            Dim source = WriteFile("binary-insert-" & spec.Name & ".dxf", bytes)
            Dim report As String
            Try
                report = DxfSorter.DxfPreparation.Describe(source)
            Catch ex As InvalidDataException
                Throw New Exception(spec.Name & ": Describe ei tohi binaarse DXF-i korral visata: " & ex.Message)
            End Try
            Using json = System.Text.Json.JsonDocument.Parse(report)
                Dim objects = json.RootElement.GetProperty("objects")
                Dim inserts, lines As System.Text.Json.JsonElement
                If Not objects.TryGetProperty("INSERT", inserts) OrElse inserts.GetInt32() <> 1 OrElse Not objects.TryGetProperty("LINE", lines) OrElse lines.GetInt32() <> 4 Then Throw New Exception(spec.Name & ": Describe peab loendama teisendatud objektid (INSERT 1, LINE 4): " & objects.ToString())
            End Using
            If Not DxfSorter.DxfPreparation.NeedsNormalization(source) Then Throw New Exception(spec.Name & ": binaarse DXF-i INSERT peab vajama ettevalmistust")
            Dim part = New DxfSorter.Drawing(source).Parts.Single()
            If part.Status.StartsWith("Detaili kastis on toetamata objekt: INSERT", StringComparison.Ordinal) <> spec.InBox OrElse (Not spec.InBox AndAlso part.Status <> "Valmis") Then Throw New Exception(spec.Name & ": eraldaja olek " & part.Status)
            If DxfSorter.DxfPreparation.NeedsPreparationForExtraction(source) <> spec.InBox Then Throw New Exception(spec.Name & ": CAD-ettevalmistus " & If(spec.InBox, "peab avanema (INSERT detaili kastis)", "ei tohi avaneda (INSERT detailidest väljas)"))
        Next
    End Sub

    Private Function TagsWithInsert(x As Double, y As Double, marker As Integer) As List(Of KeyValuePair(Of Integer, Object))
        Dim tags = HandMadeTags("PART_NAME=Blk-1\PQUANTITY=2\PTHICKNESS=5")
        Dim at = tags.FindLastIndex(Function(t) t.Key = 0 AndAlso TryCast(t.Value, String) = "ENDSEC")
        Dim insert = {(0, CObj("INSERT")), (5, CObj("300")), (8, CObj("CUT")), (2, CObj("BLK")), (10, CObj(x)), (20, CObj(y)), (30, CObj(0.0)), (1001, CObj("TESTAPP")), (1071, CObj(marker))}
        tags.InsertRange(at, insert.Select(Function(t) New KeyValuePair(Of Integer, Object)(t.Item1, t.Item2)))
        Return tags
    End Function

    ' Ridade arv nagu DxfPreparation-i tekstilugeja (StreamReader) seda näeb.
    Private Function TextLineCount(bytes As Byte()) As Integer
        Dim count = 0
        Using reader As New StreamReader(New MemoryStream(bytes, False))
            While reader.ReadLine() IsNot Nothing : count += 1 : End While
        End Using
        Return count
    End Function

    ' Struktuurilt minimaalne DXF (ainult ENTITIES, ka R12 päisega) on netDxf-ile loetamatu, eraldajale mitte (1.0.5 avas selle peaaknas):
    ' siltide otsing kasutab siis eraldajat. Siltideta minimaalne DXF läheb sildita režiimi (1.6.0).
    Private Sub MinimalDxfMainWindowRoute()
        Dim n = Function(value As Double) value.ToString(CultureInfo.InvariantCulture)
        Dim body As New List(Of String) From {"0", "SECTION", "2", "ENTITIES"}
        Dim corners = {(0.0, 0.0), (100.0, 0.0), (100.0, 60.0), (0.0, 60.0)}
        For k = 0 To 3
            body.AddRange({"0", "LINE", "8", "0", "10", n(corners(k).Item1), "20", n(corners(k).Item2), "11", n(corners((k + 1) Mod 4).Item1), "21", n(corners((k + 1) Mod 4).Item2)})
        Next
        Dim label = {"0", "MTEXT", "8", "0", "10", "20", "20", "20", "1", "PART_NAME=Min-1\PQUANTITY=2\PTHICKNESS=5"}
        Dim ending = {"0", "ENDSEC", "0", "EOF"}
        Dim r12Header = {"0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1009", "0", "ENDSEC"}
        For Each sample In {(Name:="ainult ENTITIES", Lines:=body.Concat(label).Concat(ending).ToArray()), (Name:="R12 päisega", Lines:=r12Header.Concat(body).Concat(label).Concat(ending).ToArray())}
            Dim source = WriteFile("minimal-" & sample.Lines.Length & ".dxf", Encoding.ASCII.GetBytes(String.Join(vbCrLf, sample.Lines) & vbCrLf))
            If Not DxfSorter.Drawing.HasDetailLabels(source) OrElse DxfSorter.DxfPreparation.NeedsPreparationForExtraction(source) Then Throw New Exception(sample.Name & ": peaaken peab joonise suunama eraldajasse")
            Dim d As New DxfSorter.Drawing(source)
            If d.Parts.Count <> 1 OrElse d.Parts(0).Name <> "Min-1" OrElse d.Parts(0).Quantity <> 2 OrElse d.Parts(0).Thickness <> "5" OrElse d.Parts(0).Status <> "Valmis" Then Throw New Exception(sample.Name & ": detail peab tuvastuma: " & Describe(d))
        Next
        ' 1.6.0: siltideta minimaalne DXF (netDxf seda ei loe) läheb sildita režiimi: HasDetailLabels = False ilma erindita, eraldaja leiab kontuuri.
        Dim plain = WriteFile("minimal-plain.dxf", Encoding.ASCII.GetBytes(String.Join(vbCrLf, body.Concat(ending)) & vbCrLf))
        If DxfSorter.Drawing.HasDetailLabels(plain) Then Throw New Exception("Siltideta minimaalne DXF: silte ei ole")
        Dim unlabelled As New DxfSorter.Drawing(plain)
        If unlabelled.Mode <> DxfSorter.DrawingMode.Unlabelled OrElse unlabelled.Parts.Count <> 1 OrElse unlabelled.Parts(0).Status <> DxfSorter.Part.ConfirmStatus Then Throw New Exception("Siltideta minimaalne DXF peab andma kinnitust ootava detaili: " & Describe(unlabelled))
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
