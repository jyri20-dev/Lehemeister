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
            If DxfSorter.Drawing.PlainText("\U+041F\U+043E\U+0437.2") <> "Поз.2" Then Throw New Exception("DXF Unicode koodid peavad dekodeeruma")
            Console.WriteLine("PASS: Поз./Pos, шт./pcs/TK, S=veerupäis, komapaksus, Unicode, kõver kontuur, vastuoluline kogus/paksus, mitme kihi ja lahtri piiri kontroll.")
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
