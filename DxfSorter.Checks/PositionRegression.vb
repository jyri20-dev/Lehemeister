Imports System.IO
Module PositionRegression
    Public Sub Run()
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfSorter-position-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            Dim input = Path.Combine(temp, "input.dxf")
            File.WriteAllText(input, Fixture("Поз.02/16 - 2шт.", "S=10 (AISI316)"))
            Dim drawing As New DxfSorter.Drawing(input)
            AssertPart(drawing, "02-16", 2, "10")
            Dim files = drawing.Export(Path.Combine(temp, "out"), "TEST_")
            Dim reopened = netDxf.DxfDocument.Load(files(0))
            If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 2 Then Throw New Exception("Tabeli ekspordis peavad olema ainult kontuur ja auk")
            Dim curve = DirectCast(reopened.Entities.All.First(Function(e) TypeOf e Is netDxf.Entities.Polyline2D), netDxf.Entities.Polyline2D)
            If Math.Abs(curve.Vertexes(0).Bulge - 1) > 0.000000001 Then Throw New Exception("Kõver polüjoon peab säilima")
            ' The reader takes a bulged contour and skips dimensions/splines off the
            ' cutting layer itself; only what it cannot read may open the CAD preparation.
            File.WriteAllText(input, Fixture("Поз.2 - 2шт.", "S=10", extraGeometry:=Pairs("0", "DIMENSION", "8", "DIM", "10", "0", "20", "-20") & Pairs("0", "SPLINE", "8", "INFO", "10", "0", "20", "-30")))
            If Not DxfSorter.DxfPreparation.NeedsNormalization(input) OrElse DxfSorter.DxfPreparation.NeedsPreparationForExtraction(input) Then Throw New Exception("Otse loetav positsioonitabel ei tohi avada ettevalmistuse akent")
            File.WriteAllText(input, Fixture("Поз.2 - 2шт.", "S=10", extraGeometry:=Pairs("0", "SPLINE", "8", "CUT", "10", "30", "20", "30")))
            If Not DxfSorter.DxfPreparation.NeedsPreparationForExtraction(input) Then Throw New Exception("Lõikekihi SPLINE vajab endiselt ettevalmistust")
            File.WriteAllText(input, Fixture("Pos 2 - 4 pcs", "S=2,5"))
            drawing = New DxfSorter.Drawing(input)
            AssertPart(drawing, "2", 4, "2.5")
            File.WriteAllText(input, Fixture("Поз.2 - 4шт.", "S=10", secondHeader:="S=12"))
            drawing = New DxfSorter.Drawing(input)
            If drawing.Parts(0).Status = "Valmis" Then Throw New Exception("Vastuolulisi paksuse päiseid ei tohi ära arvata")
            File.WriteAllText(input, Fixture("Поз.2", "S=10"))
            drawing = New DxfSorter.Drawing(input)
            If drawing.Parts(0).Status = "Valmis" OrElse drawing.Parts(0).Quantity <> 0 Then Throw New Exception("Puuduvat kogust ei tohi vaikimisi üheks määrata")
            File.WriteAllText(input, Fixture("Pos 2 - 2TK S=6", ""))
            drawing = New DxfSorter.Drawing(input)
            AssertPart(drawing, "2", 2, "6")
            ' Lahtri raam neljast LINE-ist (lahti võetud plokk, Explode): raam leitakse joontest (1.6.0); raami kiht ei saa lõikekihiks.
            Dim polylineFrame = Pairs("0", "LWPOLYLINE", "8", "FRAME", "70", "1", "10", "0", "20", "0", "10", "100", "20", "0", "10", "100", "20", "80", "10", "0", "20", "80")
            Dim lineFrame = Pairs("0", "LINE", "8", "FRAME", "10", "0", "20", "0", "11", "100", "21", "0") & Pairs("0", "LINE", "8", "FRAME", "10", "100", "20", "0", "11", "100", "21", "80") &
                Pairs("0", "LINE", "8", "FRAME", "10", "100", "20", "80", "11", "0", "21", "80") & Pairs("0", "LINE", "8", "FRAME", "10", "0", "20", "80", "11", "0", "21", "0")
            File.WriteAllText(input, Fixture("Pos 2 - 2TK", "S=6").Replace(polylineFrame, lineFrame))
            drawing = New DxfSorter.Drawing(input)
            AssertPart(drawing, "2", 2, "6")
            If drawing.Parts(0).EntityCount <> 2 Then Throw New Exception("Joontest raami korral peab lahtri sisu olema kontuur ja auk: " & drawing.Parts(0).EntityCount)
            AssertRejected(input, Fixture("Pos 2 - 2TK", "S=6", contourLayer:="OUTER", holeLayer:="HOLES",
                extraGeometry:=Pairs("0", "CIRCLE", "8", "HOLES", "10", "40", "20", "40", "40", "2")), "Mitu lõikekihti ei tohi kaotada väliskontuuri", temp)
            AssertRejected(input, Fixture("Pos 2 - 2TK", "S=6",
                extraGeometry:=Pairs("0", "LINE", "8", "CUT", "10", "80", "20", "50", "11", "110", "21", "50")), "Lahtri piiri ületavat lõikejoont ei tohi vaikselt välja jätta", temp)
            AssertRejected(input, Fixture("Pos 2 - 2TK 5TK S=6", "S=6"), "Vastuolulised ühikuga kogused peavad blokeerima ekspordi", temp)
            AssertRejected(input, Fixture("Pos 2 - 2TK\PQUANTITY=5", "S=6"), "Nimeline ja ühikuga kogus peavad kokku langema", temp)
            AssertRejected(input, Fixture("Pos 2 - 2TK S=6 S=10", "S=6"), "Vastuoluline kohalik paksus ei tohi asenduda päise paksusega", temp)
            AssertRejected(input, Fixture("Pos 2 - 2TK", "S=6 S=10"), "Vastuoluline veerupäis peab blokeerima ekspordi", temp)
            File.WriteAllText(input, Fixture("Pos 2 - 2TK 2pcs S=6 S=6,0\PQUANTITY=2", "S=6"))
            drawing = New DxfSorter.Drawing(input)
            AssertPart(drawing, "2", 2, "6")
            Dim languageCases As New List(Of (Label As String, Header As String, Name As String, Quantity As Integer, Thickness As String)) From {
                ("Positsioon 2 - 4 tk", "Paksus=2,5 mm", "2", 4, "2.5"),
                ("POSITSIOON NR. 02/16A\PKOGUS: 3", "PAKSUS 8", "02-16A", 3, "8"),
                ("positsioon: #2 - 2 tükki", "paksus: 10mm", "2", 2, "10"),
                ("Pos 2 - 2 tükk", "PAKSUS=6", "2", 2, "6"),
                ("Pos 2 - 2 tukki", "S=6", "2", 2, "6"),
                ("Position No. 2 - 4 pieces", "Thickness: 2.5 mm", "2", 4, "2.5"),
                ("POSITION #2 QTY=4", "THICKNESS 5", "2", 4, "5"),
                ("Pos 2 - 4 pc.", "Thickness=5mm", "2", 4, "5"),
                ("Поз. №02/16А - 2 шт.", "Толщина=10 мм", "02-16А", 2, "10"),
                ("Позиция № 2\PКоличество: 3", "Толщина 5", "2", 3, "5"),
                ("позиц.2 Кол. во=3", "Толщ.=5", "2", 3, "5"),
                ("Poz. 2 - 3 штуки", "С=5", "2", 3, "5"),
                ("Position Nr. 2 - 4 Stk.", "Dicke: 2,5 mm", "2", 4, "2.5"),
                ("Pos 2 Menge=3", "Stärke=5", "2", 3, "5"),
                ("Position 2 - 2 Stück", "Staerke 6", "2", 2, "6"),
                ("Pos 2 Anzahl=3", "Dicke=5", "2", 3, "5"),
                ("Positio 2 - 4 kpl", "Paksuus=2,5", "2", 4, "2.5"),
                ("Positio 2 Määrä: 3", "Vahvuus 5", "2", 3, "5"),
                ("Pozīcija 2 - 4 gab.", "Biezums=2,5", "2", 4, "2.5"),
                ("Pozicija 2 Daudzums=3", "Biezums 5", "2", 3, "5"),
                ("Pozicija 2 - 4 vnt.", "Storis=2,5", "2", 4, "2.5"),
                ("Poz. 2 Kiekis=3", "Storis 5", "2", 3, "5"),
                ("Pozycja 2 - 4 szt.", "Grubość=2,5", "2", 4, "2.5"),
                ("Poz. 2 Ilość: 3", "Grubosc 5", "2", 3, "5"),
                ("Position 2 - 4 st", "Tjocklek=2,5", "2", 4, "2.5"),
                ("Pos 2 Antal=3", "Tjocklek 5", "2", 3, "5"),
                ("Позиція 2\PКількість=3", "Товщина=5", "2", 3, "5"),
                ("Positsioon 2\PПоз.2\P2TK\PThickness=5\PPAKSUS=5,0", "", "2", 2, "5"),
                ("Positsioon 02-16A Kogus=3 Paksus=5", "", "02-16A", 3, "5"),
                ("Pos 2 - 2 tu" & ChrW(&H308) & "kki", "S=5", "2", 2, "5"),
                ("Pos 2A" & ChrW(&H308) & " - 2TK", "S=5", "2Ä", 2, "5"),
                ("Pos 2 - 2TK", "S=0.0001", "2", 2, "0.0001"),
                ("Pos 2 - 2TK", "S=2.3456", "2", 2, "2.3456")
            }
            For Each example In languageCases
                File.WriteAllText(input, Fixture(example.Label, example.Header))
                drawing = New DxfSorter.Drawing(input)
                AssertPart(drawing, example.Name, example.Quantity, example.Thickness)
            Next
            AssertRejected(input, Fixture("Positsioon 2 Kogus=2 QUANTITY=3", "Paksus=5"), "Eri keelte vastuolulised kogused peavad blokeerima ekspordi", temp)
            AssertRejected(input, Fixture("Позиция 2 - 2 шт. Paksus=5 Толщина=6", "S=5"), "Eri keelte vastuolulised paksused peavad blokeerima ekspordi", temp)
            AssertRejected(input, Fixture("Positsioon 2 Поз.3 - 2 tk", "S=5"), "Ühes tekstis erinevaid positsioone ei tohi ära arvata", temp)
            AssertRejected(input, Fixture("Positsioon 2 Kogus=-2 2TK", "S=5"), "Negatiivne nimeline kogus ei tohi peituda kehtiva ühiku taha", temp)
            AssertRejected(input, Fixture("Positsioon 2 - -2tk", "S=5"), "Negatiivset kogust ei tohi positiivsena lugeda", temp)
            AssertRejected(input, Fixture("Positsioon 2 - 2,5tk", "S=5"), "Murdarvulist kogust ei tohi osaliselt lugeda", temp)
            AssertRejected(input, Fixture("Positsioon 2 - 2tk Paksus=-5", "S=5"), "Negatiivset paksust ei tohi päise abil varjata", temp)
            ' Materjal S 355 ei ole paksus; paksuseta positsioon läheb kausta "Paksuseta" (J6), paksust ei valita.
            File.WriteAllText(input, Fixture("Positsioon 2 - 2tk", "GRADE=S 355"))
            drawing = New DxfSorter.Drawing(input)
            If drawing.Parts.Count <> 1 OrElse drawing.Parts(0).Thickness IsNot Nothing OrElse drawing.Parts(0).Status <> "Valmis" Then Throw New Exception("Materjali S 355 ei tohi võtta paksuseks (paksuseta positsioon): " & drawing.Parts(0).Thickness & "/" & drawing.Parts(0).Status)
            For Each malformed In {"Pos 2 Kogus=2/5", "Pos 2 Kogus=2-3", "Pos 2 Kogus=abc 2TK", "Pos 2 Kogus=2 Paksus=abc", "Pos 2 - 2TK Paksus=5/6", "Pos 2 - 2TK Thickness=0.25 in", "Pos 2 - 2TK Thickness=0.25""", "Pos 2 - 2TK Paksus=0.5 cm"}
                AssertRejected(input, Fixture(malformed, "S=5"), "Vigane või toetamata väljaväärtus ei tohi jääda märkamata: " & malformed, temp)
            Next
            For Each unrelated In {"kompositsioon 2 - 2TK", "deposition 2 - 2TK", "позиционный 2 - 2шт", "Pos 2ABC - 2TK", "Pos 2-A - 2TK", "Pos 2_ABC - 2TK", "Pos 2/ABC - 2TK", "Pos 2+AB - 2TK"}
                File.WriteAllText(input, Fixture(unrelated, "S=5"))
                ' Silti ei leita: joonis läheb sildita režiimi (1.6.0), mitte tabelirežiimi.
                drawing = New DxfSorter.Drawing(input)
                If drawing.Mode <> DxfSorter.DrawingMode.Unlabelled OrElse drawing.Parts.Any(Function(p) Not p.IsUnlabelled) Then Throw New Exception("Sõna osa ega poolikut positsiooninime ei tohi lugeda märgiks: " & unrelated)
            Next
            If DxfSorter.Drawing.PlainText("\U+041F\U+043E\U+0437.2") <> "Поз.2" Then Throw New Exception("DXF Unicode koodid peavad dekodeeruma")
            File.WriteAllText(input, Fixture("\U+041F\U+043E\U+0437.\U+2116 2 - 2\U+0448\U+0442.", "S=5"))
            AssertPart(New DxfSorter.Drawing(input), "2", 2, "5")
            File.WriteAllText(input, Fixture("Positsioon 2 - 2TK", "S=5", extraGeometry:=Pairs("0", "TEXT", "67", "1", "10", "10", "20", "10", "40", "2.5", "1", "PART_NAME=PAPER")))
            AssertPart(New DxfSorter.Drawing(input), "2", 2, "5")
            Dim paperGuides = Pairs("0", "LINE", "8", "FRAME", "67", "1", "10", "15", "20", "0", "11", "15", "21", "80") &
                Pairs("0", "LINE", "8", "TABLE", "67", "1", "10", "15", "20", "0", "11", "15", "21", "150")
            Dim paperGuideFixture = Fixture("Positsioon 2 - 2TK", "S=5", extraGeometry:=paperGuides)
            ' Paberiruumi jooned ei poolita mudeliruumi lahtrit ega piira paksuse veergu.
            File.WriteAllText(input, paperGuideFixture.Replace(Pairs("0", "LINE", "8", "TABLE", "10"), Pairs("0", "LINE", "8", "table", "10")))
            AssertPart(New DxfSorter.Drawing(input), "2", 2, "5")
            ' Käepidemeteta ASCII DXF kasutab eksportides päise ühikuid ja hoiab geomeetria mõõtmed endistena.
            File.WriteAllText(input, paperGuideFixture.Replace(Pairs("1", "AC1032"), Pairs("1", "AC1032", "9", "$INSUNITS", "70", "1")))
            drawing = New DxfSorter.Drawing(input)
            Dim inInches = netDxf.DxfDocument.Load(drawing.Export(Path.Combine(temp, "out-inches"), "").Single())
            If inInches.DrawingVariables.InsUnits <> netDxf.Units.DrawingUnits.Inches OrElse inInches.Entities.Circles.Single().Radius <> 5 Then
                Throw New Exception("Käepidemeteta DXF-i eksport peab säilitama tollid ja geomeetria.")
            End If
            Dim outerPolyline = Pairs("0", "LWPOLYLINE", "8", "OUTER", "70", "1", "10", "20", "20", "20", "42", "1", "10", "50", "20", "20", "10", "50", "20", "50", "10", "20", "20", "50")
            Dim outerLines = Pairs("0", "LINE", "8", "OUTER", "10", "20", "20", "20", "11", "50", "21", "20") &
                Pairs("0", "LINE", "8", "OUTER", "10", "50", "20", "20", "11", "50", "21", "50") &
                Pairs("0", "LINE", "8", "OUTER", "10", "50", "20", "50", "11", "20", "21", "50") &
                Pairs("0", "LINE", "8", "OUTER", "10", "20", "20", "50", "11", "20", "21", "20")
            Dim lineFixture = Fixture("Pos 2 - 2TK", "S=6", contourLayer:="OUTER", holeLayer:="HOLES").Replace(outerPolyline, outerLines)
            AssertRejected(input, lineFixture, "LINE väliskontuuri ei tohi kaotada augu kihi valimise tõttu", temp)
            Dim borderLines = Pairs("0", "LINE", "8", "OUTER", "10", "0", "20", "20", "11", "50", "21", "20") &
                Pairs("0", "LINE", "8", "OUTER", "10", "50", "20", "20", "11", "50", "21", "50") &
                Pairs("0", "LINE", "8", "OUTER", "10", "50", "20", "50", "11", "0", "21", "50") &
                Pairs("0", "LINE", "8", "OUTER", "10", "0", "20", "50", "11", "0", "21", "20")
            AssertRejected(input, lineFixture.Replace(outerLines, borderLines), "Lahtri piiri puudutavat väliskontuuri ei tohi samuti kaotada", temp)
            Dim outerArcs = Pairs("0", "ARC", "8", "OUTER", "10", "40", "20", "40", "40", "20", "50", "0", "51", "180") &
                Pairs("0", "ARC", "8", "OUTER", "10", "40", "20", "40", "40", "20", "50", "180", "51", "360")
            AssertRejected(input, lineFixture.Replace(outerLines, outerArcs), "ARC väliskontuuri ei tohi kaotada augu kihi valimise tõttu", temp)
            File.WriteAllText(input, lineFixture.Replace(Pairs("8", "HOLES"), Pairs("8", "OUTER")))
            drawing = New DxfSorter.Drawing(input)
            If drawing.Parts(0).Status <> "Valmis" OrElse drawing.Parts(0).EntityCount <> 5 Then Throw New Exception("Samal kihil LINE kontuur ja auk peavad kõik säilima")
            Console.WriteLine($"PASS: {languageCases.Count} keelte/kirjapiltide näidet; vastuolud, negatiivsed/murdarvulised kogused, sõnapiirid ja Unicode-märked.")
            Console.WriteLine("PASS: Поз./Pos, шт./pcs/TK, S=veerupäis, komapaksus, Unicode, kõver kontuur, vastuoluline kogus/paksus, mitme kihi ja lahtri piiri kontroll.")
            UnsupportedObjects(temp)
            LayerNameRegression.RunPosition()
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub
    Private Sub AssertRejected(input As String, fixture As String, message As String, temp As String)
        File.WriteAllText(input, fixture)
        Dim drawing As New DxfSorter.Drawing(input)
        If drawing.Parts.Count <> 1 OrElse drawing.Parts(0).Status = "Valmis" Then Throw New Exception(message)
        Dim output = Path.Combine(temp, "refused-" & Guid.NewGuid().ToString("N"))
        Try
            drawing.Export(output, "")
            Throw New Exception(message & ": eksport peab andma vea")
        Catch ex As InvalidOperationException
            If Directory.Exists(output) AndAlso Directory.EnumerateFiles(output, "*.dxf", SearchOption.AllDirectories).Any() Then Throw New Exception(message & ": faili ei tohi luua")
        End Try
    End Sub
    ' Toetamata objekt lõikekihil: paberiruumi objekt ja lahtrist väljas olev objekt ei lükka positsioone tagasi, lahtri sees olev annab veaoleku ainult sellele positsioonile.
    Public Sub UnsupportedObjects(temp As String)
        Dim input = Path.Combine(temp, "unsupported-position.dxf")
        File.WriteAllText(input, Fixture("Pos 2 - 4 pcs", "S=10", extraGeometry:=Pairs("0", "SPLINE", "8", "CUT", "67", "1", "11", "35", "21", "35")))
        Dim drawing As New DxfSorter.Drawing(input)
        AssertPart(drawing, "2", 4, "10")
        File.WriteAllText(input, Fixture("Pos 2 - 4 pcs", "S=10", extraGeometry:=Pairs("0", "SPLINE", "8", "CUT", "11", "500", "21", "500")))
        drawing = New DxfSorter.Drawing(input)
        AssertPart(drawing, "2", 4, "10")
        If Not drawing.Warnings.Any(Function(w) w.Contains("SPLINE") AndAlso w.Contains("CUT")) Then Throw New Exception("Lahtrist väljas olev SPLINE peab olema ignoreeritud hoiatusega, mis nimetab tüübi ja kihi")
        File.WriteAllText(input, Fixture("Pos 2 - 4 pcs", "S=10", extraGeometry:=Pairs("0", "SPLINE", "8", "CUT", "11", "30", "21", "30")))
        drawing = New DxfSorter.Drawing(input)
        If drawing.Parts(0).Status = "Valmis" OrElse Not drawing.Parts(0).Status.Contains("SPLINE") OrElse Not drawing.Parts(0).Status.Contains("CUT") Then Throw New Exception("Lahtris olev SPLINE peab andma veaoleku, mis nimetab tüübi ja kihi")
        ' AutoCADi paberiruumi märge on tühikutega täidetud ("     1").
        File.WriteAllText(input, Fixture("Pos 2 - 4 pcs", "S=10", extraGeometry:=Pairs("0", "SPLINE", "8", "CUT", "67", "     1", "11", "35", "21", "35")))
        drawing = New DxfSorter.Drawing(input)
        AssertPart(drawing, "2", 4, "10")
        ' Lõikekihi täide, tahke ala ja mitmikjoon ei tohi lõikest vaikselt välja jääda: lahter saab veaoleku.
        For Each extra In {Pairs("0", "HATCH", "8", "CUT", "10", "0", "20", "0", "30", "0", "10", "30", "20", "30", "10", "40", "20", "40"),
                           Pairs("0", "SOLID", "8", "CUT", "10", "30", "20", "30", "11", "40", "21", "30", "12", "35", "22", "40", "13", "35", "23", "40"),
                           Pairs("0", "MLINE", "8", "CUT", "10", "30", "20", "30", "11", "30", "21", "30", "11", "40", "21", "40")}
            File.WriteAllText(input, Fixture("Pos 2 - 4 pcs", "S=10", extraGeometry:=extra))
            drawing = New DxfSorter.Drawing(input)
            Dim kind = extra.Split(ChrW(10))(1)
            If drawing.Parts(0).Status = "Valmis" OrElse Not drawing.Parts(0).Status.Contains(kind) Then Throw New Exception("Lõikekihi " & kind & " lahtris peab andma veaoleku, sai " & drawing.Parts(0).Status)
        Next
        ' Mõõt lõikekihil ei ole lõikegeomeetria ja jäetakse vahele (J5).
        File.WriteAllText(input, Fixture("Pos 2 - 4 pcs", "S=10", extraGeometry:=Pairs("0", "DIMENSION", "8", "CUT", "10", "30", "20", "30", "11", "40", "21", "30")))
        AssertPart(New DxfSorter.Drawing(input), "2", 4, "10")
        Console.WriteLine("PASS: tabelirežiimi toetamata objektid (paberiruum, lahtrist väljas, lahtri sees, lõikekihi täide/SOLID/MLINE, mõõt lõikekihil).")
    End Sub
    Private Sub AssertPart(drawing As DxfSorter.Drawing, name As String, quantity As Integer, thickness As String)
        If drawing.Parts.Count <> 1 Then Throw New Exception("Peab leidma ühe positsiooni")
        Dim p = drawing.Parts(0)
        If p.Status <> "Valmis" OrElse p.Name <> name OrElse p.Quantity <> quantity OrElse p.Thickness <> thickness OrElse p.EntityCount <> 2 Then Throw New Exception($"Vale positsioon: {p.Name}/{p.Quantity}/{p.Thickness}/{p.Status}/{p.EntityCount}")
    End Sub
    Private Function Pairs(ParamArray values As String()) As String
        Return String.Join(vbLf, values) & vbLf
    End Function
    Private Function Fixture(label As String, header As String, Optional secondHeader As String = "", Optional contourLayer As String = "CUT", Optional holeLayer As String = "CUT", Optional extraGeometry As String = "") As String
        Dim result = Pairs("0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1032", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") &
            Pairs("0", "LINE", "8", "TABLE", "10", "-10", "20", "-1000", "11", "-10", "21", "200") &
            Pairs("0", "LINE", "8", "TABLE", "10", "110", "20", "-1000", "11", "110", "21", "200") &
            Pairs("0", "LWPOLYLINE", "8", "FRAME", "70", "1", "10", "0", "20", "0", "10", "100", "20", "0", "10", "100", "20", "80", "10", "0", "20", "80") &
            Pairs("0", "LWPOLYLINE", "8", contourLayer, "70", "1", "10", "20", "20", "20", "42", "1", "10", "50", "20", "20", "10", "50", "20", "50", "10", "20", "20", "50") &
            Pairs("0", "CIRCLE", "8", holeLayer, "10", "35", "20", "35", "40", "5") &
            Pairs("0", "TEXT", "8", "INFO", "10", "10", "20", "70", "40", "2.5", "1", label)
        If header <> "" Then result &= Pairs("0", "TEXT", "8", "TABLE", "10", "10", "20", "100", "40", "2.5", "1", header)
        If secondHeader <> "" Then result &= Pairs("0", "TEXT", "8", "TABLE", "10", "15", "20", "100", "40", "2.5", "1", secondHeader)
        Return result & extraGeometry & Pairs("0", "ENDSEC", "0", "EOF")
    End Function
End Module
