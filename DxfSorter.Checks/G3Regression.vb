Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions

' Rühm g3: UI edenemise/katkestuse eemaldus (J8) ja mitteblokeerivad parandused (jõudlus, hoiatused, salvestuse varuvariant).
Module G3Regression
    ' GitHubi jagatud runner on aeglasem kui arendaja arvuti: piir 8 s (parandatud kood võtab 0,2-1,2 s, 1.0.4 ja 1.3.0 10-90 s).
    Private Const TimeLimitSeconds As Double = 8

    Public Sub Run()
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfSorter-g3-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            PublicApiLikeVersion104()
            Console.WriteLine("PASS: g3 (J8): Core'i avalik API on nagu 1.0.4, edenemist ega katkestamist ei ole.")
            RayBundleIsFast(temp)
            DuplicateKeysFindShiftedCopies(temp)
            FarLabelDoesNotSlowDown(temp)
            PositionTableIsFast(temp)
            TouchingPartsHaveOwnWarning(temp)
            SkippedObjectsNamedByPart(temp)
            SkippedObjectsNamedByPartInPositionTable(temp)
            ExportWorksWhenSourceCannotBeRead(temp)
            Console.WriteLine("PASS: g3: kiirtekimp, duplikaadivõtmed, kauge silt, positsioonitabel, kokkupuutuvad detailid, väljajäetud objektid detaili kaupa, salvestuse varuvariant.")
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub

    ' J8: Jüri 1.0.4 Core'i avalik API ei sisalda edenemist (IProgress, LoadProgress) ega katkestamist (CancellationToken).
    Private Sub PublicApiLikeVersion104()
        Dim core = GetType(DxfSorter.Drawing).Assembly
        Dim bad = core.GetExportedTypes().Where(Function(t) t.Name.Contains("Progress")).Select(Function(t) t.FullName).ToList()
        If bad.Count > 0 Then Throw New Exception("Core'i avalikus API-s ei tohi olla edenemise tüüpe: " & String.Join(", ", bad))
        Dim constructors = GetType(DxfSorter.Drawing).GetConstructors()
        If constructors.Length <> 1 OrElse constructors(0).GetParameters().Length <> 1 OrElse constructors(0).GetParameters()(0).ParameterType <> GetType(String) Then Throw New Exception("Drawing peab olema üks avalik konstruktor Drawing(path As String)")
        Dim exportMethod = GetType(DxfSorter.Drawing).GetMethod("Export")
        Dim names = exportMethod.GetParameters().Select(Function(p) p.ParameterType.Name).ToList()
        If Not names.SequenceEqual({"String", "String", "Boolean", "Boolean"}) Then Throw New Exception("Export parameetrid peavad olema kaust, eesliide, tekstid, kogus: " & String.Join(", ", names))
    End Sub

    ' 4000 kiirt samast nurgast ühes veerandis: kõigil sama piirkasti alumine vasak nurk, duplikaadikontroll ei tohi minna ruutajaks.
    Private Sub RayBundleIsFast(temp As String)
        Const rays = 4000
        Dim sb As New StringBuilder(Header())
        sb.Append(Square(1000))
        For i = 0 To rays - 1
            Dim a = (0.01 + 89.98 * i / (rays - 1)) * Math.PI / 180
            sb.Append(Line(0, 0, 900 * Math.Cos(a), 900 * Math.Sin(a), "0"))
        Next
        ' Viis täpset duplikaati vastupidises suunas.
        For Each i In {10, 100, 1000, 2000, 3000}
            Dim a = (0.01 + 89.98 * i / (rays - 1)) * Math.PI / 180
            sb.Append(Line(900 * Math.Cos(a), 900 * Math.Sin(a), 0, 0, "0"))
        Next
        sb.Append(Label("QUANTITY=1\PPART_NAME=RAYS\PTHICKNESS=5", 800, 100)).Append(Footer())
        Dim input = Path.Combine(temp, "rays.dxf")
        File.WriteAllText(input, sb.ToString())
        Dim watch = Stopwatch.StartNew()
        Dim d As New DxfSorter.Drawing(input)
        watch.Stop()
        If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 4 + rays Then Throw New Exception($"Kiirtekimbul peab olema üks valmis detail {4 + rays} objektiga, aga on {d.Parts.Count} detaili, {d.Parts(0).Status}, {d.Parts(0).EntityCount} objekti")
        If Not d.Warnings.Any(Function(w) w.Contains("5 objekti jäeti välja") AndAlso w.Contains("5 duplikaati")) Then Throw New Exception("Viie duplikaadi kohta peab olema hoiatus")
        CheckTime("4000 kiirt samast nurgast", watch)
    End Sub

    ' Duplikaadi kandidaadid võtmega (DuplicateIndex) peavad leidma kõik tolerantsi sees olevad koopiad ka lahtripiiri lähedal
    ' (lahtri suurus 0,05, tolerants 0,01): LINE (ka vastupidises suunas), CIRCLE, ARC ja LWPOLYLINE. Tolerantsist suuremad nihked ja teise kihi koopiad jäävad alles.
    Private Sub DuplicateKeysFindShiftedCopies(temp As String)
        Const count = 300
        Dim random As New Random(20261009)
        Dim sb As New StringBuilder(Header())
        sb.Append(Square(1000))
        Dim shapes As New List(Of Shape)
        For i = 0 To count - 1
            shapes.Add(New Shape(random, 0)) : shapes.Add(New Shape(random, 1)) : shapes.Add(New Shape(random, 2)) : shapes.Add(New Shape(random, 3))
        Next
        For Each s In shapes : sb.Append(s.ToDxf(0, 0, 0, False, "0")) : Next
        ' Tolerantsist suurem nihe (0,02): jääb alles.
        For Each s In shapes : sb.Append(s.ToDxf(0.02, 0, 0, False, "0")) : Next
        ' Tolerantsi sees (kuni 0,0045 igal koordinaadil, kaare otspunktidel kokku alla 0,01), LINE ja polüjoon pooltel vastupidises suunas: eemaldatakse.
        Dim shifted As Integer = 0
        For Each s In shapes
            sb.Append(s.ToDxf(random.NextDouble() * 0.009 - 0.0045, random.NextDouble() * 0.009 - 0.0045, random.NextDouble() * 0.009 - 0.0045, random.Next(2) = 0, "0"))
            shifted += 1
        Next
        ' Sama kuju teisel kihil (nt lõige ja märgistus): jääb alles.
        For Each s In shapes : sb.Append(s.ToDxf(0, 0, 0, False, "MARK")) : Next
        sb.Append(Label("QUANTITY=1\PPART_NAME=DUPS\PTHICKNESS=5", 990, 990)).Append(Footer())
        Dim input = Path.Combine(temp, "dups.dxf")
        File.WriteAllText(input, sb.ToString())
        Dim d As New DxfSorter.Drawing(input)
        Dim expected = 4 + shapes.Count * 3
        If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" Then Throw New Exception("Duplikaatide failis peab olema üks valmis detail, aga staatus on " & d.Parts(0).Status)
        If d.Parts(0).EntityCount <> expected Then Throw New Exception($"Pärast duplikaatide eemaldamist peab detailil olema {expected} objekti (originaal, nihe 0,02 ja teine kiht), aga on {d.Parts(0).EntityCount}: tolerantsi sees olevaid koopiaid jäi alles või eemaldati liiga palju")
        If Not d.Warnings.Any(Function(w) w.Contains(shifted.ToString(CultureInfo.InvariantCulture) & " objekti jäeti välja") AndAlso w.Contains(shifted.ToString(CultureInfo.InvariantCulture) & " duplikaati")) Then Throw New Exception($"Hoiatuses peab olema {shifted} duplikaati: " & String.Join(" | ", d.Warnings))
    End Sub

    ' Üks kauge silt ei tohi ruudustikku (otsingupuud) ühte lahtrisse suruda: sama joonis kauge sildiga ei tohi olla palju aeglasem kui ilma.
    Private Sub FarLabelDoesNotSlowDown(temp As String)
        Const count = 12000
        Dim plain = Path.Combine(temp, "grid.dxf"), far = Path.Combine(temp, "grid-far.dxf")
        Dim text = GridFixture(count)
        File.WriteAllText(plain, text)
        File.WriteAllText(far, text.Replace(Footer(), Label("QUANTITY=1\PPART_NAME=FAR\PTHICKNESS=5", 1.0E+9, 1.0E+9) & Footer()))
        ' Parim kahest laadimisest: üksik hetkeline koormus arvutis ei tohi katset ära rikkuda.
        Dim watch As New Stopwatch()
        Dim plainSeconds = Double.MaxValue, farSeconds = Double.MaxValue
        Dim a As DxfSorter.Drawing = Nothing, b As DxfSorter.Drawing = Nothing
        For attempt = 1 To 2
            watch.Restart()
            a = New DxfSorter.Drawing(plain)
            plainSeconds = Math.Min(plainSeconds, watch.Elapsed.TotalSeconds)
            watch.Restart()
            b = New DxfSorter.Drawing(far)
            farSeconds = Math.Min(farSeconds, watch.Elapsed.TotalSeconds)
        Next
        If a.Parts.Count <> count OrElse a.Parts.Any(Function(p) p.Status <> "Valmis" OrElse p.EntityCount <> 5) Then Throw New Exception("Ruudustiku joonisel peavad kõik detailid olema valmis, 5 objektiga")
        If b.Parts.Count <> count + 1 OrElse b.Parts.Take(count).Any(Function(p) p.Status <> "Valmis" OrElse p.EntityCount <> 5) OrElse b.Parts(count).Status <> "Infoteksti ümber ei leitud kontuuri" Then Throw New Exception("Kauge sildiga joonisel peavad ruudustiku detailid jääma valmis ja kauge silt andma veaoleku")
        Console.WriteLine($"  {count} detaili ilma kauge sildita {plainSeconds:F2} s, kauge sildiga {farSeconds:F2} s")
        If farSeconds > 1.5 * plainSeconds + 0.5 Then Throw New Exception($"Ruutaeg: kauge sildiga joonis võttis {farSeconds:F1} s, ilma {plainSeconds:F1} s")
    End Sub

    ' 1500 positsiooni (raam, lõikekontuur, ring, tekst, paksuse päis): iga positsiooni kohta ei tohi kogu objektide loendit läbi vaadata.
    Private Sub PositionTableIsFast(temp As String)
        Const count = 1500
        Dim input = Path.Combine(temp, "positions.dxf")
        Dim sb As New StringBuilder(Header())
        sb.Append(Line(-10, -10, -10, count * 100 + 200, "TABLE")).Append(Line(110, -10, 110, count * 100 + 200, "TABLE"))
        For i = 0 To count - 1
            Dim y = i * 100.0
            sb.Append(ClosedPolyline("FRAME", 0, y, 100, y, 100, y + 80, 0, y + 80))
            sb.Append(ClosedPolyline("CUT", 20, y + 20, 50, y + 20, 50, y + 50, 20, y + 50))
            sb.Append(Pairs("0", "CIRCLE", "8", "CUT", "10", "75", "20", Num(y + 35), "40", "5"))
            sb.Append(Pairs("0", "TEXT", "8", "INFO", "10", "10", "20", Num(y + 70), "40", "2.5", "1", "Pos " & (i + 1).ToString(CultureInfo.InvariantCulture) & " - 2 pcs"))
        Next
        sb.Append(Pairs("0", "TEXT", "8", "TABLE", "10", "10", "20", Num(count * 100 + 100), "40", "2.5", "1", "S=10")).Append(Footer())
        File.WriteAllText(input, sb.ToString())
        Dim watch = Stopwatch.StartNew()
        Dim d As New DxfSorter.Drawing(input)
        watch.Stop()
        If d.Parts.Count <> count Then Throw New Exception($"Tabelis peab olema {count} positsiooni, aga on {d.Parts.Count}")
        For i = 0 To count - 1
            Dim p = d.Parts(i)
            If p.Name <> (i + 1).ToString(CultureInfo.InvariantCulture) OrElse p.Status <> "Valmis" OrElse p.Quantity <> 2 OrElse p.Thickness <> "10" OrElse p.EntityCount <> 2 Then Throw New Exception($"Positsioon {i + 1} valesti seotud: {p.Name}/{p.Quantity}/{p.Thickness}/{p.Status}/{p.EntityCount}")
        Next
        If d.Warnings.Count <> 1 Then Throw New Exception("Tabelirežiimis peab olema ainult kihi hoiatus, aga hoiatusi on " & d.Warnings.Count)
        CheckTime($"{count} positsiooni tabelirežiimis", watch)
    End Sub

    ' Kaks ühise servaga detaili: ühendatud kontuur ei ole "lahtine ots", vaid kokkupuutuvad detailid.
    Private Sub TouchingPartsHaveOwnWarning(temp As String)
        Dim input = Path.Combine(temp, "touching.dxf")
        File.WriteAllText(input, Header() & Square(100) & Line(100, 0, 200, 0, "0") & Line(200, 0, 200, 100, "0") & Line(200, 100, 100, 100, "0") & Line(100, 100, 100, 0, "0") &
                          Label("QUANTITY=1\PPART_NAME=Touch-1\PTHICKNESS=5", 50, 50) & Label("QUANTITY=1\PPART_NAME=Touch-2\PTHICKNESS=5", 150, 50) & Footer())
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Any(Function(p) p.Status = "Valmis") Then Throw New Exception("Kokkupuutuvad detailid ei tohi olla valmis")
        If d.Warnings.Any(Function(w) w.Contains("lahtine ots")) Then Throw New Exception("Kokkupuutuvate detailide kohta ei tohi olla eksitavat lahtise otsa hoiatust: " & String.Join(" | ", d.Warnings))
        If d.Warnings.Where(Function(w) w.Contains("Touch-1") AndAlso w.Contains("Touch-2") AndAlso w.Contains("ühes ühendatud kontuuris")).Count() <> 1 Then Throw New Exception("Kokkupuutuvate detailide kohta peab olema üks eraldi hoiatus, mis nimetab mõlemad detailid: " & String.Join(" | ", d.Warnings))
        ' Tavaline lahtine ots annab endiselt oma hoiatuse.
        File.WriteAllText(input, Header() & Line(0, 0, 100, 0, "0") & Line(100, 0, 100, 100, "0") & Line(100, 100, 0, 100, "0") & Label("QUANTITY=1\PPART_NAME=Open\PTHICKNESS=5", 50, 50) & Footer())
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse Not d.Warnings.Any(Function(w) w.Contains("Open") AndAlso w.Contains("lahtine ots")) Then Throw New Exception("Üksiku detaili lahtine ots peab andma lahtise otsa hoiatuse")
    End Sub

    ' Väljajäetud objektid (külmutatud kiht, duplikaat) nimetatakse hoiatuses detaili järgi, kelle kontuuris nad olid; üldkokkuvõte jääb alles.
    Private Sub SkippedObjectsNamedByPart(temp As String)
        Dim layers = Pairs("0", "SECTION", "2", "TABLES", "0", "TABLE", "2", "LAYER", "70", "2",
                           "0", "LAYER", "2", "0", "70", "0", "62", "7", "6", "Continuous",
                           "0", "LAYER", "2", "FRZ", "70", "1", "62", "7", "6", "Continuous", "0", "ENDTAB", "0", "ENDSEC")
        Dim input = Path.Combine(temp, "skipped.dxf")
        Dim body = Square(100) & Line(100, 0, 0, 0, "0") & Line(30, 30, 60, 60, "FRZ") &
                   Line(300, 0, 400, 0, "0") & Line(400, 0, 400, 100, "0") & Line(400, 100, 300, 100, "0") & Line(300, 100, 300, 0, "0") &
                   Line(1000, 0, 1100, 0, "0") & Line(1100, 0, 1000, 0, "0") &
                   Label("QUANTITY=1\PPART_NAME=A\PTHICKNESS=5", 50, 50) & Label("QUANTITY=1\PPART_NAME=B\PTHICKNESS=5", 350, 50)
        File.WriteAllText(input, Pairs("0", "SECTION", "2", "HEADER", "0", "ENDSEC") & layers & Pairs("0", "SECTION", "2", "ENTITIES") & body & Footer())
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 2 OrElse d.Parts.Any(Function(p) p.Status <> "Valmis") OrElse d.Parts(0).EntityCount <> 4 OrElse d.Parts(1).EntityCount <> 4 Then Throw New Exception("Kahel detailil peab olema 4 objekti ja staatus Valmis: " & String.Join(" | ", d.Parts.Select(Function(p) p.Name & "/" & p.Status & "/" & p.EntityCount)))
        If Not d.Warnings.Any(Function(w) w.StartsWith("3 objekti jäeti välja") AndAlso w.Contains("FRZ") AndAlso w.Contains("2 duplikaati")) Then Throw New Exception("Üldkokkuvõte (3 objekti: 1 külmutatud, 2 duplikaati) puudub: " & String.Join(" | ", d.Warnings))
        Dim byPart = d.Warnings.Where(Function(w) w.StartsWith("Detail ")).ToList()
        If byPart.Count <> 1 OrElse Not (byPart(0).StartsWith("Detail A: 2 objekti jäeti välja") AndAlso byPart(0).Contains("FRZ") AndAlso byPart(0).Contains("1 duplikaat")) Then Throw New Exception("Detaili A kohta peab olema üks hoiatus (2 objekti: FRZ ja duplikaat) ja detaili B kohta mitte ühtegi: " & String.Join(" | ", d.Warnings))
        ' Üle 10 mõjutatud detaili: 10 rida ja kokkuvõtte rida.
        Dim many As New StringBuilder(Header())
        For i = 0 To 11
            Dim x = i * 200.0
            many.Append(Line(x, 0, x + 100, 0, "0")).Append(Line(x + 100, 0, x + 100, 100, "0")).Append(Line(x + 100, 100, x, 100, "0")).Append(Line(x, 100, x, 0, "0"))
            many.Append(Line(x + 100, 0, x, 0, "0"))
            many.Append(Label("QUANTITY=1\PPART_NAME=M" & i.ToString(CultureInfo.InvariantCulture) & "\PTHICKNESS=5", x + 50, 50))
        Next
        File.WriteAllText(input, many.Append(Footer()).ToString())
        d = New DxfSorter.Drawing(input)
        If d.Parts.Count <> 12 OrElse d.Parts.Any(Function(p) p.Status <> "Valmis") Then Throw New Exception("12 detaili peavad olema valmis")
        If d.Warnings.Where(Function(w) w.StartsWith("Detail ")).Count() <> 10 OrElse Not d.Warnings.Any(Function(w) w.StartsWith("Veel 2 detaili")) Then Throw New Exception("Hoiatusi detaili kaupa peab olema 10 ja kokkuvõte 'Veel 2 detaili': " & String.Join(" | ", d.Warnings))
    End Sub

    ' Sama tabelirežiimis: duplikaat positsiooni lahtris nimetatakse positsiooni järgi.
    Private Sub SkippedObjectsNamedByPartInPositionTable(temp As String)
        Const count = 3
        Dim input = Path.Combine(temp, "positions-skipped.dxf")
        Dim sb As New StringBuilder(Header())
        sb.Append(Line(-10, -10, -10, count * 100 + 200, "TABLE")).Append(Line(110, -10, 110, count * 100 + 200, "TABLE"))
        For i = 0 To count - 1
            Dim y = i * 100.0
            sb.Append(ClosedPolyline("FRAME", 0, y, 100, y, 100, y + 80, 0, y + 80))
            sb.Append(ClosedPolyline("CUT", 20, y + 20, 50, y + 20, 50, y + 50, 20, y + 50))
            sb.Append(Pairs("0", "CIRCLE", "8", "CUT", "10", "75", "20", Num(y + 35), "40", "5"))
            If i = 1 Then sb.Append(Pairs("0", "CIRCLE", "8", "CUT", "10", "75.002", "20", Num(y + 35), "40", "5"))
            sb.Append(Pairs("0", "TEXT", "8", "INFO", "10", "10", "20", Num(y + 70), "40", "2.5", "1", "Pos " & (i + 1).ToString(CultureInfo.InvariantCulture) & " - 2 pcs"))
        Next
        sb.Append(Pairs("0", "TEXT", "8", "TABLE", "10", "10", "20", Num(count * 100 + 100), "40", "2.5", "1", "S=10")).Append(Footer())
        File.WriteAllText(input, sb.ToString())
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> count OrElse d.Parts.Any(Function(p) p.Status <> "Valmis" OrElse p.EntityCount <> 2) Then Throw New Exception("Tabelis peab olema 3 valmis positsiooni 2 objektiga: " & String.Join(" | ", d.Parts.Select(Function(p) p.Name & "/" & p.Status & "/" & p.EntityCount)))
        If Not d.Warnings.Any(Function(w) w.StartsWith("1 objekt jäeti välja") AndAlso w.Contains("1 duplikaat")) Then Throw New Exception("Üldkokkuvõte puudub: " & String.Join(" | ", d.Warnings))
        Dim byPart = d.Warnings.Where(Function(w) w.StartsWith("Detail ")).ToList()
        If byPart.Count <> 1 OrElse Not byPart(0).StartsWith("Detail 2: 1 objekt jäeti välja (1 duplikaat)") Then Throw New Exception("Positsiooni 2 kohta peab olema üks hoiatus: " & String.Join(" | ", d.Warnings))
    End Sub

    ' Kui netDxf ei suuda algdokumenti lugeda (käepidemetega, aga puuduliku struktuuriga fail; SPLINE ilma kontrollpunktideta) või ühte objekti
    ' sellest ei leita, ei tohi eksport peatuda: detail kirjutatakse joonise andmetest ja hoiatus ütleb, mis lihtsustati.
    Private Sub ExportWorksWhenSourceCannotBeRead(temp As String)
        Dim input = Path.Combine(temp, "handles.dxf")
        Dim handled = Pairs("0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1015", "9", "$INSUNITS", "70", "6", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") &
            HandledLine("A1", 0, 0, 100, 0) & HandledLine("A2", 100, 0, 100, 60) & HandledLine("A3", 100, 60, 0, 60) & HandledLine("A4", 0, 60, 0, 0) &
            Pairs("0", "MTEXT", "5", "C1", "8", "0", "10", "50", "20", "30", "1", "QUANTITY=2\PPART_NAME=Fb-1\PTHICKNESS=5")
        Dim spline = Pairs("0", "SPLINE", "5", "B1", "8", "0", "70", "0", "71", "3", "72", "0", "73", "0", "74", "4", "11", "0.0", "21", "80.0", "31", "0.0", "11", "30.0", "21", "100.0", "31", "0.0", "11", "60.0", "21", "80.0", "31", "0.0", "11", "100.0", "21", "100.0", "31", "0.0")
        For Each extra In {"", spline}
            File.WriteAllText(input, handled & extra & Footer())
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 4 Then Throw New Exception("Käepidemetega failis peab olema üks valmis detail 4 objektiga")
            Dim folder = Path.Combine(temp, "fallback" & extra.Length.ToString(CultureInfo.InvariantCulture))
            Dim files = d.Export(folder, "")
            If files.Count <> 1 Then Throw New Exception("Varuvariandiga eksport peab andma ühe faili")
            Dim reopened = netDxf.DxfDocument.Load(files(0))
            If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 4 Then Throw New Exception("Varuvariandiga salvestatud faili peab saama avada ja selles peab olema 4 objekti")
            If reopened.DrawingVariables.InsUnits <> netDxf.Units.DrawingUnits.Meters Then Throw New Exception("Varuvariandiga salvestatud faili ühikud peavad olema päisest (meetrid), aga on " & reopened.DrawingVariables.InsUnits.ToString())
            If Not d.Warnings.Any(Function(w) w.Contains("CAD-struktuuri ei saanud täielikult lugeda")) Then Throw New Exception("Varuvariandi kohta peab olema hoiatus: " & String.Join(" | ", d.Warnings))
        Next
        ' netDxf loeb faili, aga ühel objektil puudub käepide: see objekt ehitatakse joonise andmetest, ülejäänud kopeeritakse algdokumendist.
        Dim doc As New netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
        doc.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector3(0, 0, 0), New netDxf.Vector3(100, 0, 0)))
        doc.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector3(100, 0, 0), New netDxf.Vector3(100, 60, 0)))
        doc.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector3(100, 60, 0), New netDxf.Vector3(0, 60, 0)))
        doc.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector3(0, 60, 0), New netDxf.Vector3(0, 0, 0)))
        doc.Entities.Add(New netDxf.Entities.MText("QUANTITY=1\PPART_NAME=Mix-1\PTHICKNESS=5", New netDxf.Vector3(50, 30, 0), 2.5, 0))
        Using stream As New MemoryStream()
            doc.Save(stream, False)
            Dim text = Encoding.UTF8.GetString(stream.ToArray())
            Dim stripped = New Regex("(?<=\r?\nLINE\r?\n)\s*5\r?\n[0-9A-Fa-f]+\r?\n").Replace(text, "", 1)
            If stripped = text Then Throw New Exception("Katse ettevalmistus: LINE-i käepide ei leitud")
            File.WriteAllText(input, stripped)
        End Using
        Dim mixed As New DxfSorter.Drawing(input)
        If mixed.Parts.Count <> 1 OrElse mixed.Parts(0).Status <> "Valmis" OrElse mixed.Parts(0).EntityCount <> 4 Then Throw New Exception("Segafailis peab olema üks valmis detail 4 objektiga")
        Dim mixedFiles = mixed.Export(Path.Combine(temp, "mixed"), "")
        Dim mixedReopened = netDxf.DxfDocument.Load(mixedFiles(0))
        If mixedReopened Is Nothing OrElse mixedReopened.Entities.All.Count() <> 4 Then Throw New Exception("Segafailist salvestatud fail peab sisaldama 4 objekti")
        If Not mixed.Warnings.Any(Function(w) w.Contains("ei leitud algdokumendist 1 objekti")) Then Throw New Exception("Algdokumendist puuduva objekti kohta peab olema hoiatus: " & String.Join(" | ", mixed.Warnings))
    End Sub

    Private Sub CheckTime(what As String, watch As Stopwatch)
        Console.WriteLine($"  {what}: {watch.Elapsed.TotalSeconds:F2} s")
        If watch.Elapsed.TotalSeconds > TimeLimitSeconds Then Throw New Exception($"Ruutaeg: {what} võttis {watch.Elapsed.TotalSeconds:F1} s (lubatud {TimeLimitSeconds} s)")
    End Sub

    Private Function Num(value As Double) As String
        Return value.ToString("R", CultureInfo.InvariantCulture)
    End Function
    Private Function Pairs(ParamArray values As String()) As String
        Return String.Join(vbLf, values) & vbLf
    End Function
    Private Function Header() As String
        Return Pairs("0", "SECTION", "2", "HEADER", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES")
    End Function
    Private Function Footer() As String
        Return Pairs("0", "ENDSEC", "0", "EOF")
    End Function
    Private Function Line(x1 As Double, y1 As Double, x2 As Double, y2 As Double, layer As String) As String
        Return Pairs("0", "LINE", "8", layer, "10", Num(x1), "20", Num(y1), "11", Num(x2), "21", Num(y2))
    End Function
    Private Function HandledLine(handle As String, x1 As Double, y1 As Double, x2 As Double, y2 As Double) As String
        Return Pairs("0", "LINE", "5", handle, "8", "0", "10", Num(x1), "20", Num(y1), "11", Num(x2), "21", Num(y2))
    End Function
    Private Function ClosedPolyline(layer As String, ParamArray xy As Double()) As String
        Dim sb As New StringBuilder(Pairs("0", "LWPOLYLINE", "8", layer, "90", (xy.Length \ 2).ToString(CultureInfo.InvariantCulture), "70", "1"))
        For i = 0 To xy.Length - 1 Step 2
            sb.Append(Pairs("10", Num(xy(i)), "20", Num(xy(i + 1))))
        Next
        Return sb.ToString()
    End Function
    Private Function Square(size As Double) As String
        Return Line(0, 0, size, 0, "0") & Line(size, 0, size, size, "0") & Line(size, size, 0, size, "0") & Line(0, size, 0, 0, "0")
    End Function
    Private Function Label(text As String, x As Double, y As Double) As String
        Return Pairs("0", "MTEXT", "10", Num(x), "20", Num(y), "1", text)
    End Function
    ' count ruudukujulist detaili (külg 100, auk keskel, silt nurgas) 200 mm sammuga.
    Private Function GridFixture(count As Integer) As String
        Dim sb As New StringBuilder(Header())
        For i = 0 To count - 1
            Dim x = (i Mod 60) * 200.0, y = (i \ 60) * 200.0
            sb.Append(Line(x, y, x + 100, y, "0")).Append(Line(x + 100, y, x + 100, y + 100, "0")).Append(Line(x + 100, y + 100, x, y + 100, "0")).Append(Line(x, y + 100, x, y, "0"))
            sb.Append(Pairs("0", "CIRCLE", "10", Num(x + 75), "20", Num(y + 75), "40", "5"))
            sb.Append(Label("QUANTITY=1\PPART_NAME=P" & i.ToString(CultureInfo.InvariantCulture) & "\PTHICKNESS=5", x + 20, y + 20))
        Next
        Return sb.Append(Footer()).ToString()
    End Function

    ' Juhuslik joon, ring, kaar või kolme tipuga polüjoon duplikaadikatse jaoks.
    Private Class Shape
        Private ReadOnly kind As Integer
        Private ReadOnly v(7) As Double
        Public Sub New(random As Random, kind As Integer)
            Me.kind = kind
            ' Pooled väärtused lahtripiiri (0,05 kordsed) peal või selle kõrval.
            For i = 0 To v.Length - 1
                Dim value = 100 + random.NextDouble() * 800
                v(i) = If(random.Next(2) = 0, Math.Round(value / 0.05) * 0.05 + (random.Next(3) - 1) * 0.0049, value)
            Next
            If kind = 1 Then v(2) = 5 + random.NextDouble() * 40
            If kind = 2 Then
                v(2) = 5 + random.NextDouble() * 40
                v(3) = random.NextDouble() * 360
                v(4) = (v(3) + 30 + random.NextDouble() * 270) Mod 360
            End If
        End Sub
        ' dx, dy, dr: nihe (kaare ja ringi puhul dr raadiuse nihe); reverse: LINE ja polüjoon vastupidises suunas.
        Public Function ToDxf(dx As Double, dy As Double, dr As Double, reverse As Boolean, layer As String) As String
            Select Case kind
                Case 0
                    Dim a = New Double() {v(0) + dx, v(1) + dy}, b = New Double() {v(2) + dy, v(3) + dr}
                    If reverse Then Return Line(b(0), b(1), a(0), a(1), layer)
                    Return Line(a(0), a(1), b(0), b(1), layer)
                Case 1
                    Return Pairs("0", "CIRCLE", "8", layer, "10", Num(v(0) + dx), "20", Num(v(1) + dy), "40", Num(v(2) + dr))
                Case 2
                    Return Pairs("0", "ARC", "8", layer, "10", Num(v(0) + dx), "20", Num(v(1) + dy), "40", Num(v(2) + dr), "50", Num(v(3)), "51", Num(v(4)))
                Case Else
                    Dim points = New Double()() {New Double() {v(0) + dx, v(1) + dy}, New Double() {v(2) + dy, v(3) + dr}, New Double() {v(4) + dr, v(5) + dx}}
                    If reverse Then Array.Reverse(points)
                    Return Pairs("0", "LWPOLYLINE", "8", layer, "90", "3", "70", "0") & String.Concat(points.Select(Function(p) Pairs("10", Num(p(0)), "20", Num(p(1)))))
            End Select
        End Function
    End Class
End Module
