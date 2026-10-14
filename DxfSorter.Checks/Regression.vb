Imports System.Globalization
Imports System.IO
Imports System.Text
Module Regression
    Public Sub Run()
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfSorter-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            Dim valid = Fixture("QUANTITY=2\PPART_NAME=5131+B\PTHICKNESS=5")
            Dim input = Path.Combine(temp, "input.dxf")
            File.WriteAllText(input, valid)
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts.Count <> 1 OrElse d.Parts(0).EntityCount <> 5 Then Throw New Exception("Kontuur ja auk peavad kuuluma ühte detaili")
            ' Reproduces the Windows sharing violation caused by ReadAllBytes:
            ' a CAD-style writable handle permits other readers, but still
            ' requires our reader to share write access back to that handle.
            Using cad As New FileStream(input, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)
                d = New DxfSorter.Drawing(input)
                If d.Parts.Count <> 1 OrElse d.Parts(0).EntityCount <> 5 Then Throw New Exception("Avatud CAD-fail peab olema loetav")
                ' The window runs these before the part reader on every load.
                DxfSorter.DxfPreparation.Describe(input)
                If DxfSorter.DxfPreparation.NeedsNormalization(input) Then Throw New Exception("Avatud CAD-faili ettevalmistuse kontroll peab olema loetav")
            End Using
            If OperatingSystem.IsWindows() Then
                Using exclusive As New FileStream(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
                    Try
                        d = New DxfSorter.Drawing(input)
                        Throw New Exception("Täielikult lukustatud fail peab andma arusaadava vea")
                    Catch ex As IOException
                        If Not ex.Message.Contains("Sulge joonis") OrElse ex.InnerException Is Nothing Then Throw
                    End Try
                    ' Peaaken vaatab enne lugemist DWG-sisu (IsDwgFile) ja silte (HasDetailLabels): lukus .dxf annab sama teate "Sulge joonis …".
                    If DxfSorter.Drawing.IsDwgFile(input) Then Throw New Exception("Lukustatud DXF ei ole DWG")
                    For Each check In New Action() {Sub() DxfSorter.DxfPreparation.Describe(input), Sub() DxfSorter.DxfPreparation.NeedsNormalization(input), Sub() DxfSorter.Drawing.HasDetailLabels(input)}
                        Try
                            check()
                            Throw New Exception("Lukustatud faili ettevalmistuse kontroll peab andma arusaadava vea")
                        Catch ex As IOException
                            If Not ex.Message.Contains("Sulge joonis") OrElse ex.InnerException Is Nothing Then Throw
                        End Try
                    Next
                End Using
                Console.WriteLine("PASS: Windowsi jagatud CAD-fail ja täielik faililukk.")
            Else
                Console.WriteLine("PASS: jagatud CAD-fail. SKIP: Windowsi täieliku faililuku semantika.")
            End If
            d = New DxfSorter.Drawing(input)
            Dim files = d.Export(Path.Combine(temp, "out"), "EM2746_")
            If Path.GetFileName(files(0)) <> "EM2746_5131+B_2TK.dxf" Then Throw New Exception("Vale failinimi")
            Dim noPrefix = d.Export(Path.Combine(temp, "no-prefix"), "", includeQuantity:=False)
            If Path.GetFileName(noPrefix(0)) <> "5131+B.dxf" Then Throw New Exception("Tühja eesliitega peab jääma ainult detailinimi")
            Dim prefixedNoQuantity = d.Export(Path.Combine(temp, "prefix-no-quantity"), "EM2746_", includeQuantity:=False)
            If Path.GetFileName(prefixedNoQuantity(0)) <> "EM2746_5131+B.dxf" Then Throw New Exception("Koguse lisamine peab olema eesliitest sõltumatu")
            Dim quantityNoPrefix = d.Export(Path.Combine(temp, "quantity-no-prefix"), "", includeQuantity:=True)
            If Path.GetFileName(quantityNoPrefix(0)) <> "5131+B_2TK.dxf" Then Throw New Exception("Kogust peab saama lisada ka eesliiteta")
            Dim withLabels = d.Export(Path.Combine(temp, "with-labels"), "EM2746_", True)
            Dim reopened = netDxf.DxfDocument.Load(withLabels(0))
            If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 6 Then Throw New Exception("Infotekstiga eksport peab taasavanema")
            Dim russian = Fixture("QUANTITY=2\PPART_NAME=Пластина\PTHICKNESS=5").Replace(Pairs("2", "HEADER"), Pairs("2", "HEADER", "9", "$ACADVER", "1", "AC1015", "9", "$DWGCODEPAGE", "3", "ANSI_1251"))
            File.WriteAllText(input, russian, Encoding.GetEncoding(1251))
            d = New DxfSorter.Drawing(input)
            If d.Parts(0).Name <> "Пластина" Then Throw New Exception("Vanema vene DXF-i ANSI_1251 päist peab kasutama")
            Dim russianFiles = d.Export(Path.Combine(temp, "russian-codepage"), "", includeQuantity:=False)
            If Path.GetFileName(russianFiles(0)) <> "Пластина.dxf" Then Throw New Exception("Vene detailinimi peab säilima ekspordis")
            File.WriteAllText(input, Fixture("QUANTITY=1.5\PPART_NAME=TEST\PTHICKNESS=5"))
            d = New DxfSorter.Drawing(input)
            If d.Parts(0).Status = "Valmis" Then Throw New Exception("Murdarvuline kogus ei tohi sobida")
            File.WriteAllText(input, Fixture("QUANTITY=2\PPART_NAME=TEST"))
            d = New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).Thickness IsNot Nothing Then Throw New Exception("Puuduv paksus: detail on paksuseta, paksust ei valita vaikimisi")
            For Each localized In {"PART_NAME=TEST\PKOGUS=2\PPAKSUS=5", "PART_NAME=TEST\PКоличество: 2\PТолщина: 5 мм", "PART_NAME=TEST\PMenge=2\PDicke=5", "PART_NAME=TEST\PMäärä=2\PPaksuus=5"}
                File.WriteAllText(input, Fixture(localized, utf8:=True))
                d = New DxfSorter.Drawing(input)
                If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).Quantity <> 2 OrElse d.Parts(0).Thickness <> "5" Then Throw New Exception("PART_NAME peab toetama ka eri keelte kogust/paksust: " & localized)
            Next
            For Each contradictory In {"QUANTITY=2\PKOGUS=3\PPART_NAME=TEST\PTHICKNESS=5", "QUANTITY=2\PPART_NAME=TEST\PTHICKNESS=5\PPAKSUS=6", "QUANTITY=-2\PKOGUS=2\PPART_NAME=TEST\PTHICKNESS=5", "QUANTITY=2.5\PKOGUS=2\PPART_NAME=TEST\PTHICKNESS=5"}
                File.WriteAllText(input, Fixture(contradictory))
                d = New DxfSorter.Drawing(input)
                If d.Parts(0).Status = "Valmis" Then Throw New Exception("PART_NAME eri keelte vastuolud ja vigased kogused peavad andma vea")
            Next
            Dim positionLabel = Pairs("0", "TEXT", "10", "140", "20", "40", "40", "2", "1", "Positsioon 7 - 2TK S=5")
            File.WriteAllText(input, valid.Replace(Pairs("0", "ENDSEC", "0", "EOF"), positionLabel & Pairs("0", "ENDSEC", "0", "EOF")))
            Try
                d = New DxfSorter.Drawing(input)
                Throw New Exception("Segavormingus jooniselt ei tohi positsioone vaikselt välja jätta")
            Catch ex As InvalidDataException
                If Not ex.Message.Contains("korraga PART_NAME") Then Throw
            End Try
            Dim secondLabel = Pairs("0", "MTEXT", "10", "40", "20", "40", "1", "QUANTITY=1\PPART_NAME=SECOND\PTHICKNESS=8")
            File.WriteAllText(input, valid.Replace(Pairs("0", "ENDSEC", "0", "EOF"), secondLabel & Pairs("0", "ENDSEC", "0", "EOF")))
            d = New DxfSorter.Drawing(input)
            If d.Parts.Any(Function(p) p.Status = "Valmis") Then Throw New Exception("Kaks silti ühes kontuuris peavad olema ebaselged")
            File.WriteAllText(input, valid.Replace(Pairs("0", "ENDSEC", "0", "EOF"), Pairs("0", "INSERT", "2", "BLOCK1") & Pairs("0", "ENDSEC", "0", "EOF")))
            d = New DxfSorter.Drawing(input)
            If d.Parts.Any(Function(p) p.Status = "Valmis" OrElse Not p.Status.Contains("INSERT")) Then Throw New Exception("Asukohata INSERT: detail peab saama veaoleku, mis nimetab tüübi (kogu joonist tagasi ei lükata)")
            Try
                DxfSorter.Drawing.SafeName("../escape")
                Throw New Exception("Kaustast väljumine peab olema keelatud")
            Catch ex As ArgumentException
            End Try
            Console.WriteLine("PASS: aukude seostamine, failinimi, vigane kogus, puuduv paksus, ebaselged sildid, INSERT ja keelatud failinimi.")
            LabelInHole(temp)
            UnsupportedObjects(temp)
            IntegrationFixes(temp)
            LayerNameRegression.RunPartName()
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub
    ' Silt augu sees: detailiks peab saama väliskontuur, mitte ainult auk. Päris detail teise detaili augus ja L-kuju lovis olev detail jäävad endiseks.
    Public Sub LabelInHole(temp As String)
        Dim input = Path.Combine(temp, "hole.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LabelXY(50, 30, "HoleLbl"), RectXY(200, 0, 300, 60), CircleXY(225, 30, 8), LabelXY(270, 45, "Ctrl")))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 2 OrElse d.Parts.Any(Function(p) p.Status <> "Valmis" OrElse p.EntityCount <> 5) Then Throw New Exception("Silt augu sees: detailiks peab saama väliskontuur koos august (5 objekti), mitte ainult auk")
        If Not d.Warnings.Any(Function(w) w.Contains("HoleLbl")) Then Throw New Exception("Silt augu sees: valitud väliskontuuri kohta peab olema hoiatus")
        Dim reopened = netDxf.DxfDocument.Load(d.Export(Path.Combine(temp, "hole-out"), "")(0))
        If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 5 Then Throw New Exception("Silt augu sees: eksporditud detailis peab olema väliskontuur ja auk")
        File.WriteAllText(input, Doc(RectXY(0, 0, 200, 200), CircleXY(100, 100, 40), CircleXY(100, 100, 10), LabelXY(20, 20, "Plate"), LabelXY(100, 100, "Disc")))
        d = New DxfSorter.Drawing(input)
        Dim disc = d.Parts.First(Function(p) p.Name = "Disc"), plate = d.Parts.First(Function(p) p.Name = "Plate")
        If disc.Status <> "Valmis" OrElse disc.EntityCount <> 1 OrElse plate.Status = "Valmis" Then Throw New Exception("Detail teise detaili augus (oma sildiga) peab jääma eraldi detailiks ja ümbritsev plaat tagasi lükatud")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 100), RectXY(50, 50, 150, 150), CircleXY(75, 75, 5), LabelXY(75, 75, "Amb"), RectXY(300, 0, 400, 60), LabelXY(310, 10, "Ctrl")))
        d = New DxfSorter.Drawing(input)
        If d.Parts.First(Function(p) p.Name = "Amb").Status = "Valmis" Then Throw New Exception("Silt augus kahe kattuva välisrühma sees ei tohi vaikimisi detailiks saada")
        File.WriteAllText(input, Doc(Pairs("0", "LINE", "10", "0", "20", "0", "11", "100", "21", "0") & Pairs("0", "LINE", "10", "100", "20", "0", "11", "100", "21", "40") & Pairs("0", "LINE", "10", "100", "20", "40", "11", "40", "21", "40") &
            Pairs("0", "LINE", "10", "40", "20", "40", "11", "40", "21", "100") & Pairs("0", "LINE", "10", "40", "20", "100", "11", "0", "21", "100") & Pairs("0", "LINE", "10", "0", "20", "100", "11", "0", "21", "0"), RectXY(50, 50, 90, 90), LabelXY(10, 10, "L"), LabelXY(70, 70, "Notch")))
        d = New DxfSorter.Drawing(input)
        If d.Parts.First(Function(p) p.Name = "Notch").Status <> "Valmis" OrElse d.Parts.First(Function(p) p.Name = "L").Status = "Valmis" Then Throw New Exception("L-kuju lovis olev detail peab jääma eraldi detailiks ja L tagasi lükatud")
        File.WriteAllText(input, Doc(RectXY(-50, -50, 150, 110), RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LabelXY(70, 45, "Framed")))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 5 Then Throw New Exception("Ühe detaili ümber olev raam ei tohi detailiks saada")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), RectXY(40, 20, 60, 40), LabelXY(50, 30, "RectHole"), RectXY(200, 0, 300, 60), LabelXY(210, 10, "Ctrl")))
        d = New DxfSorter.Drawing(input)
        If d.Parts.First(Function(p) p.Name = "RectHole").Status = "Valmis" Then Throw New Exception("Silt ristkülikukujulises augus on ebaselge (võib olla ka raamiga ümbritsetud detail), ei tohi vaikimisi detailiks saada")
        File.WriteAllText(input, Doc(RectXY(-50, -50, 150, 110), RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LabelXY(50, 30, "FramedHole")))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status = "Valmis" Then Throw New Exception("Silt augus ühe detaili ja selle raami sees on ebaselge, ei tohi vaikimisi detailiks saada")
        Console.WriteLine("PASS: silt augu sees (väliskontuur, ebaselge seos, detail teise detaili augus, L-kuju lovi, raam ühe detaili ümber).")
    End Sub
    ' Toetamata objekt ei lükka kogu joonist tagasi: paberiruum ja kaugel olevad objektid ignoreeritakse hoiatusega, detaili kastis olev objekt annab veaoleku ainult sellele detailile.
    Public Sub UnsupportedObjects(temp As String)
        Dim input = Path.Combine(temp, "unsupported.dxf")
        Dim parts = RectXY(0, 0, 100, 60) & CircleXY(50, 30, 10) & LabelXY(70, 45, "A") & RectXY(200, 0, 300, 60) & CircleXY(250, 30, 10) & LabelXY(270, 45, "B")
        Dim load = Function(extra As String) As DxfSorter.Drawing
                       File.WriteAllText(input, Doc(parts, extra))
                       Return New DxfSorter.Drawing(input)
                   End Function
        Dim d = load(Pairs("0", "VIEWPORT", "67", "1", "8", "VIEWPORTS", "10", "100", "20", "100", "40", "180", "41", "120"))
        If d.Parts.Count <> 2 OrElse d.Parts.Any(Function(p) p.Status <> "Valmis" OrElse p.EntityCount <> 5) Then Throw New Exception("Paberiruumi VIEWPORT ei tohi detaile tagasi lükata")
        d = load(Pairs("0", "POINT", "8", "DEFPOINTS", "10", "5000", "20", "5000"))
        If d.Parts.Any(Function(p) p.Status <> "Valmis") OrElse Not d.Warnings.Any(Function(w) w.Contains("POINT") AndAlso w.Contains("DEFPOINTS")) Then Throw New Exception("Kaugel olev POINT peab olema ignoreeritud hoiatusega, mis nimetab tüübi ja kihi")
        d = load(Pairs("0", "DIMENSION", "8", "MOOT", "10", "0", "20", "-15", "11", "50", "21", "-15", "13", "0", "23", "0", "14", "100", "24", "0"))
        If d.Parts.Any(Function(p) p.Status <> "Valmis" OrElse p.EntityCount <> 5) OrElse Not d.Warnings.Any(Function(w) w.Contains("DIMENSION") AndAlso w.Contains("MOOT")) Then Throw New Exception("Detaili kastis olev DIMENSION jäetakse vahele hoiatusega, mis nimetab tüübi ja kihi (ei lähe lõikesse)")
        d = load(Pairs("0", "SPLINE", "8", "CUT", "11", "240", "21", "10", "11", "260", "21", "50"))
        If d.Parts.First(Function(p) p.Name = "B").Status.Contains("SPLINE") = False OrElse d.Parts.First(Function(p) p.Name = "A").Status <> "Valmis" Then Throw New Exception("Detaili kastis olev SPLINE peab andma veaoleku ainult sellele detailile")
        d = load(Pairs("0", "LWPOLYLINE", "8", "0", "70", "1", "10", "10", "20", "10", "42", "0.5", "10", "40", "20", "10", "10", "40", "20", "40"))
        If d.Parts.First(Function(p) p.Name = "A").Status.Contains("LWPOLYLINE") = False OrElse d.Parts.First(Function(p) p.Name = "B").Status <> "Valmis" Then Throw New Exception("Detaili kastis olev kõver polüjoon peab andma veaoleku ainult sellele detailile")
        d = load(Pairs("0", "ARC", "8", "0", "10", "-50", "20", "30", "40", "10", "50", "0", "51", "90", "210", "0", "220", "0", "230", "-1"))
        If d.Parts.First(Function(p) p.Name = "A").Status.Contains("ARC") = False Then Throw New Exception("Peegeldatud ARC, mis asub maailmakoordinaatides detaili sees, peab andma veaoleku")
        d = load(Pairs("0", "ARC", "8", "0", "10", "50", "20", "30", "40", "10", "50", "0", "51", "90", "210", "0", "220", "0", "230", "-1"))
        If d.Parts.Any(Function(p) p.Status <> "Valmis") OrElse Not d.Warnings.Any(Function(w) w.Contains("ARC")) Then Throw New Exception("Peegeldatud ARC, mis asub maailmakoordinaatides detailist väljas, peab olema ignoreeritud hoiatusega")
        d = load(Pairs("0", "INSERT", "8", "0", "2", "B1", "10", "50", "20", "30"))
        If d.Parts.First(Function(p) p.Name = "A").Status.Contains("INSERT") = False Then Throw New Exception("Detaili kastis olev INSERT peab andma veaoleku")
        d = load(Pairs("0", "INSERT", "8", "0", "2", "B1", "10", "150", "20", "0"))
        If d.Parts.Any(Function(p) p.Status <> "Valmis") OrElse Not d.Warnings.Any(Function(w) w.Contains("INSERT")) Then Throw New Exception("Detailidest väljas olev INSERT peab olema ignoreeritud hoiatusega")
        ' Asukohata geomeetriat kandev objekt ei lükka kogu joonist tagasi, kuid ei tohi vaikimisi ignoreeritud olla: detailid veaolekus.
        d = load(Pairs("0", "3DSOLID", "8", "SOLIDS"))
        If d.Parts.Any(Function(p) p.Status = "Valmis" OrElse Not p.Status.Contains("3DSOLID") OrElse Not p.Status.Contains("SOLIDS")) Then Throw New Exception("Objekt, mille asukohta ei saa tuvastada, ei tohi vaikimisi ignoreeritud olla: detailid veaolekus, teates tüüp ja kiht")
        Console.WriteLine("PASS: toetamata objektid (paberiruum, kauged objektid, detaili kastis olevad objektid, peegeldatud ARC, asukohata objekt).")
    End Sub
    ' Liitmise järel tehtud parandused: AutoCADi paberiruumi vorming, objektide asukohapunktid, kihid ja duplikaadid, sildi vigane koordinaat.
    Public Sub IntegrationFixes(temp As String)
        Dim input = Path.Combine(temp, "integration.dxf")
        Dim parts = RectXY(0, 0, 100, 60) & CircleXY(50, 30, 10) & LabelXY(70, 45, "A") & RectXY(200, 0, 300, 60) & CircleXY(250, 30, 10) & LabelXY(270, 45, "B")
        Dim load = Function(extra As String) As DxfSorter.Drawing
                       File.WriteAllText(input, Doc(parts, extra))
                       Return New DxfSorter.Drawing(input)
                   End Function
        Dim bothReady = Function(d As DxfSorter.Drawing) d.Parts.Count = 2 AndAlso d.Parts.All(Function(p) p.Status = "Valmis" AndAlso p.EntityCount = 5)
        ' AutoCAD kirjutab 16-bitised täisarvud tühikutega: paberiruumi objekt ("     1") ei tohi detaile tagasi lükata.
        If Not bothReady(load(Pairs("0", "VIEWPORT", "67", "     1", "8", "VIEWPORTS", "10", "50", "20", "30", "40", "180", "41", "120"))) Then Throw New Exception("Tühikutega täidetud paberiruumi märge (67 = '     1') peab ka paberiruumi objekti välja jätma")
        ' Asukohapunktid: ELLIPSE peatelje vektor, SPLINE puutuja, HATCH-i kõrgusepunkt ja VIEWPORT-i lisapunktid ei ole asukohad.
        If Not bothReady(load(Pairs("0", "ELLIPSE", "8", "0", "10", "5000", "20", "5000", "11", "50", "21", "30", "40", "0.5", "41", "0", "42", "6.28"))) Then Throw New Exception("Kauge ELLIPSE-i peatelje vektor ei tohi detaili tagasi lükata")
        If Not bothReady(load(Pairs("0", "SPLINE", "8", "0", "12", "50", "22", "30", "13", "60", "23", "30", "10", "5000", "20", "5000", "10", "5100", "20", "5000"))) Then Throw New Exception("Kauge SPLINE-i puutuja ei tohi detaili tagasi lükata")
        If Not bothReady(load(Pairs("0", "HATCH", "8", "0", "10", "0", "20", "0", "30", "0", "10", "5000", "20", "5000", "10", "5100", "20", "5000"))) Then Throw New Exception("Kauge HATCH-i kõrgusepunkt (0,0) ei tohi detaili tagasi lükata")
        ' Defpoints kihi toetamata objekt (nt mõõtmise definitsioonipunktid) ei lähe lõikesse ega lükka detaili tagasi.
        Dim hidden = load(Pairs("0", "DIMENSION", "8", "Defpoints", "10", "0", "20", "-15", "11", "50", "21", "-15", "13", "0", "23", "0", "14", "100", "24", "0"))
        If Not bothReady(hidden) OrElse Not hidden.Warnings.Any(Function(w) w.Contains("Defpoints")) Then Throw New Exception("Defpoints kihi DIMENSION peab olema välja jäetud hoiatusega")
        ' Sama joon kahel kihil (lõige ja märgistus) ei ole duplikaat: mõlemad jäävad alles.
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LabelXY(70, 45, "Layers"), Pairs("0", "LINE", "8", "MARK", "10", "0", "20", "0", "11", "100", "21", "0")))
        Dim layers = New DxfSorter.Drawing(input)
        If layers.Parts(0).Status <> "Valmis" OrElse layers.Parts(0).EntityCount <> 6 Then Throw New Exception("Sama joon eri kihtidel peab jääma alles (6 objekti), aga on " & layers.Parts(0).EntityCount)
        ' Meetrites joonisel ($INSUNITS 6) on 8 mm pilu kaks serva eraldi jooned, mitte duplikaat.
        Dim meters = Pairs("0", "SECTION", "2", "HEADER", "9", "$INSUNITS", "70", "6", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") & RectXY(0, 0, 1, 0.6) & LabelXY(0.1, 0.1, "Meter") &
            Pairs("0", "LINE", "10", "0.4", "20", "0.3", "11", "0.5", "21", "0.3") & Pairs("0", "LINE", "10", "0.4", "20", "0.308", "11", "0.5", "21", "0.308") & Pairs("0", "ENDSEC", "0", "EOF")
        File.WriteAllText(input, meters)
        Dim m = New DxfSorter.Drawing(input)
        If m.Parts(0).Status <> "Valmis" OrElse m.Parts(0).EntityCount <> 6 Then Throw New Exception("Meetrites joonisel peab 8 mm pilu kaks serva jääma alles (6 objekti), aga on " & m.Parts(0).EntityCount)
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), LabelXY(70, 45, "Dup"), Pairs("0", "LINE", "10", "0.004", "20", "0", "11", "100", "21", "0.004")))
        Dim dup = New DxfSorter.Drawing(input)
        If dup.Parts(0).EntityCount <> 4 Then Throw New Exception("Ühikuta joonisel on tolerants 0,01: peaaegu täpne duplikaat tuleb eemaldada, aga objekte on " & dup.Parts(0).EntityCount)
        ' Vigase koordinaadiga silt ei lükka kogu joonist tagasi (varem FormatException), silt ise saab veaoleku.
        File.WriteAllText(input, Doc(parts, Pairs("0", "MTEXT", "10", "abc", "20", "5", "1", "PART_NAME=Broken")))
        Dim broken = New DxfSorter.Drawing(input)
        If broken.Parts.Count <> 3 OrElse broken.Parts.First(Function(p) p.Name = "Broken").Status = "Valmis" OrElse broken.Parts.Where(Function(p) p.Status = "Valmis").Count() <> 2 Then Throw New Exception("Vigase koordinaadiga silt peab saama veaoleku ja teised detailid jääma valmis")
        Console.WriteLine("PASS: paberiruumi märge tühikutega, asukohapunktid (ELLIPSE, SPLINE, HATCH), Defpoints kihi objektid, kihtideülene koopia, meetrite tolerants ja vigane sildi koordinaat.")
    End Sub
    Private Function N(value As Double) As String
        Return value.ToString(CultureInfo.InvariantCulture)
    End Function
    Private Function RectXY(x0 As Double, y0 As Double, x1 As Double, y1 As Double) As String
        Return Pairs("0", "LINE", "10", N(x0), "20", N(y0), "11", N(x1), "21", N(y0)) & Pairs("0", "LINE", "10", N(x1), "20", N(y0), "11", N(x1), "21", N(y1)) &
            Pairs("0", "LINE", "10", N(x1), "20", N(y1), "11", N(x0), "21", N(y1)) & Pairs("0", "LINE", "10", N(x0), "20", N(y1), "11", N(x0), "21", N(y0))
    End Function
    Private Function CircleXY(x As Double, y As Double, r As Double) As String
        Return Pairs("0", "CIRCLE", "10", N(x), "20", N(y), "40", N(r))
    End Function
    Private Function LabelXY(x As Double, y As Double, name As String) As String
        Return Pairs("0", "MTEXT", "10", N(x), "20", N(y), "1", "QUANTITY=1\PPART_NAME=" & name & "\PTHICKNESS=5")
    End Function
    Private Function Doc(ParamArray entities As String()) As String
        Return Pairs("0", "SECTION", "2", "HEADER", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") & String.Concat(entities) & Pairs("0", "ENDSEC", "0", "EOF")
    End Function
    Private Function Pairs(ParamArray values As String()) As String
        Return String.Join(vbLf, values) & vbLf
    End Function
    Private Function Fixture(label As String, Optional utf8 As Boolean = False) As String
        Return Pairs("0", "SECTION", "2", "HEADER") & If(utf8, Pairs("9", "$ACADVER", "1", "AC1032"), "") & Pairs("0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") &
            Pairs("0", "LINE", "10", "0", "20", "0", "11", "100", "21", "0") &
            Pairs("0", "LINE", "10", "100", "20", "0", "11", "100", "21", "100") &
            Pairs("0", "LINE", "10", "100", "20", "100", "11", "0", "21", "100") &
            Pairs("0", "LINE", "10", "0", "20", "100", "11", "0", "21", "0") &
            Pairs("0", "CIRCLE", "10", "75", "20", "75", "40", "5") &
            Pairs("0", "MTEXT", "10", "20", "20", "20", "1", label) &
            Pairs("0", "ENDSEC", "0", "EOF")
    End Function
End Module
