Imports System.IO
Imports System.Text
' Sisendi lugemise kontrollid: $DWGCODEPAGE (1250, 1251, 1257, 932 jt), BOM, reavahetused,
' lõpu tühjad read ja vigane UTF-8. Iga kontroll jookseb eraldi, et ebaõnnestumisel
' näeks korraga kõiki vigaseid juhtumeid.
Module InputRegression
    Private failures As New List(Of String)
    Private temp As String
    Private ReadOnly Utf8 As New UTF8Encoding(False)
    Private ReadOnly Bom As Byte() = {&HEF, &HBB, &HBF}
    Private ReadOnly Utf16Bom As Byte() = {&HFF, &HFE}

    Public Sub Run()
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        failures.Clear()
        temp = Path.Combine(Path.GetTempPath(), "DxfSorter-input-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            ' Leid 2: koodileht ($DWGCODEPAGE)
            For Each c In {("AC1015", "ANSI_1250", 1250, "Łódź-ą1"), ("AC1015", "ANSI_1251", 1251, "Деталь-1"), ("AC1018", "ANSI_1251", 1251, "Деталь-1"), ("AC1015", "ANSI_1257", 1257, "Šaht-ž1"),
                           ("AC1015", "ANSI_932", 932, "部品-ソ表1"), ("AC1015", "ANSI_936", 936, "零件-1"), ("AC1015", "ANSI_949", 949, "부품-1"), ("AC1015", "ANSI_950", 950, "鋼板-1"), ("AC1015", "DOS866", 866, "Деталь-1")}
                Dim spec = c
                Check($"koodileht {spec.Item2} ({spec.Item1})", Sub() AssertName(Encoding.GetEncoding(spec.Item3).GetBytes(Fixture(spec.Item1, spec.Item2, spec.Item4)), spec.Item4))
            Next
            Check("ANSI_1252 ja puuduv $DWGCODEPAGE jäävad Windows-1252 ilma hoiatuseta", AddressOf Windows1252)
            Check("ASCII-ühildumatu koodileht (ANSI_1200, ANSI_500) loetakse Windows-1252 ja annab hoiatuse", AddressOf AsciiIncompatibleCodePage)
            Check("tühi $DWGCODEPAGE väärtus ei anna hoiatust", Sub() AssertNoWarning(Encoding.GetEncoding(1252).GetBytes(Fixture("AC1015", "X", "Õäöü-1").Replace("3" & vbLf & "X" & vbLf, "3" & vbLf & vbLf)), "Õäöü-1"))
            Check("R2000 $DWGCODEPAGE = UTF-8 ja Windows-1252 baidid: hoiatus, mitte U+FFFD", AddressOf Utf8HeaderWithAnsiBytes)
            Check("UTF-8 BOM ja UTF-8 baidid vana (ANSI_1252) päisega", Sub() AssertName(Bom.Concat(Utf8.GetBytes(Fixture("AC1015", "ANSI_1252", "Деталь-1"))).ToArray(), "Деталь-1"))
            Check("lõpus Ctrl-Z ja NUL täide", Sub() AssertName(Utf8.GetBytes(Fixture("AC1032", "", "Деталь-1") & ChrW(26) & New String(ChrW(0), 40)), "Деталь-1"))
            Check("mitte-numbrilise grupikoodi teade on lühike", AddressOf LongGarbageMessage)
            Check("R2007+ on UTF-8 ka siis, kui $DWGCODEPAGE on ANSI_1251", Sub() AssertName(Utf8.GetBytes(Fixture("AC1032", "ANSI_1251", "Деталь-1")), "Деталь-1"))
            Check("tundmatu koodileht annab Windows-1252 ja hoiatuse", AddressOf UnknownCodePage)
            Check("AutoCADi $DWGCODEPAGE nimed (ANSI_, DOS, 8859_, BIG5, GB2312, KSC5601 jt) vastavad õigele koodilehele", AddressOf CodePageNames)
            Check("positsioonitabel (Поз., шт.) R2000 ANSI_1251 failis", AddressOf CyrillicPositionTable)
            Check("eksport: failinimi ja infotekst ANSI_1251 failist", AddressOf ExportFromCp1251)
            ' Leid 7: sisendi lugemine
            Dim cyr = Fixture("AC1032", "ANSI_1252", "Деталь-1")
            Check("UTF-8 BOM (R2007+)", Sub() AssertName(Bom.Concat(Utf8.GetBytes(cyr)).ToArray(), "Деталь-1"))
            Check("UTF-8 BOM ja ANSI_1251 (R2000)", Sub() AssertName(Bom.Concat(Encoding.GetEncoding(1251).GetBytes(Fixture("AC1015", "ANSI_1251", "Деталь-1"))).ToArray(), "Деталь-1"))
            Check("ainult CR reavahetused", Sub() AssertName(Utf8.GetBytes(cyr.Replace(vbLf, vbCr)), "Деталь-1"))
            Check("CRLF, LF ja topelt-CR (CR CR LF) segamini", Sub() AssertName(Utf8.GetBytes(String.Concat(cyr.Split(ChrW(10)).Select(Function(line, i) line & {vbCrLf, vbLf, vbCr & vbCrLf}(i Mod 3)))), "Деталь-1"))
            Check("faili lõpus mitu tühja rida", Sub() AssertName(Utf8.GetBytes(cyr & vbLf & vbLf & vbCrLf & "   " & vbCrLf & vbLf), "Деталь-1"))
            Check("vigane UTF-8 (R2007+ päis, Windows-1252 baidid): hoiatus, mitte erind", AddressOf InvalidUtf8)
            Check("vigane UTF-8 ja ANSI_1251 päis: varu on päise koodileht", Sub() AssertName(Encoding.GetEncoding(1251).GetBytes(Fixture("AC1032", "ANSI_1251", "Деталь-1")), "Деталь-1"))
            Check("BOM, CR, tühjad read ja vigane UTF-8 korraga; eksport töötab", AddressOf EverythingAtOnce)
            Check("UTF-16 fail annab eestikeelse vea", Sub() AssertRejected(Utf16Bom.Concat(Encoding.Unicode.GetBytes(cyr)).ToArray(), "UTF-16"))
            Check("mitte-numbriline grupikood annab eestikeelse vea", Sub() AssertRejected(Utf8.GetBytes(Pairs("0", "SECTION", "2", "ENTITIES", "abc", "LINE", "0", "ENDSEC", "0", "EOF")), "rida 5"))
        Finally
            Directory.Delete(temp, True)
        End Try
        If failures.Count > 0 Then Throw New Exception("Sisendi lugemise kontrollid ebaõnnestusid (" & failures.Count & "):" & vbLf & String.Join(vbLf, failures))
        Console.WriteLine("PASS: koodilehed (1250, 1251, 1257, 932, 936, 949, 950, DOS866, AutoCADi nimede tabel), UTF-8 eelisjärjekord, tundmatu koodileht, BOM, CR-reavahetused, lõpu tühjad read, vigane UTF-8, UTF-16 ja vigane grupikood.")
    End Sub

    Private Sub Windows1252()
        Dim ansi = Encoding.GetEncoding(1252)
        AssertNoWarning(ansi.GetBytes(Fixture("AC1015", "ANSI_1252", "Õäöü-1")), "Õäöü-1")
        AssertNoWarning(ansi.GetBytes(Fixture("AC1015", "", "Õäöü-1")), "Õäöü-1")
    End Sub
    Private Sub AssertNoWarning(bytes As Byte(), expected As String)
        AssertName(bytes, expected)
        Dim d = Load(bytes)
        If d.Warnings.Count <> 0 Then Throw New Exception("Hoiatust ei tohi olla: " & d.Warnings(0))
    End Sub
    Private Sub AsciiIncompatibleCodePage()
        For Each page In {"ANSI_1200", "ANSI_500"}
            Dim d = Load(Encoding.GetEncoding(1252).GetBytes(Fixture("AC1015", page, "Õäöü-1")))
            If d.Parts(0).Name <> "Õäöü-1" OrElse Not d.Warnings.Any(Function(w) w.Contains("koodileht")) Then Throw New Exception(page & ": tekst peab jääma Windows-1252 ja olema hoiatus")
        Next
    End Sub
    Private Sub Utf8HeaderWithAnsiBytes()
        Dim d = Load(Encoding.GetEncoding(1252).GetBytes(Fixture("AC1015", "UTF-8", "Õäöü-1")))
        If d.Parts(0).Name <> "Õäöü-1" OrElse Not d.Warnings.Any(Function(w) w.Contains("UTF-8")) Then Throw New Exception("Vigased UTF-8 baidid peavad andma hoiatuse ja Windows-1252 teksti: " & d.Parts(0).Name)
    End Sub
    Private Sub LongGarbageMessage()
        Try
            Load(Utf8.GetBytes(New String("x"c, 500) & vbLf & "0" & vbLf))
        Catch ex As InvalidDataException When ex.Message.Length < 160
            Return
        End Try
        Throw New Exception("Mitte-numbrilise grupikoodi teade peab olema lühike")
    End Sub
    Private Sub UnknownCodePage()
        Dim d = Load(Encoding.GetEncoding(1252).GetBytes(Fixture("AC1015", "ANSI_9999", "Õäöü-1")))
        If d.Parts(0).Name <> "Õäöü-1" Then Throw New Exception("Tundmatu koodilehe korral peab tekst jääma Windows-1252: " & d.Parts(0).Name)
        If Not d.Warnings.Any(Function(w) w.Contains("koodileht")) Then Throw New Exception("Tundmatu koodileht peab andma hoiatuse")
    End Sub
    Private Sub CodePageNames()
        For Each c In {("ANSI_1250", 1250), ("ANSI_1251", 1251), ("ansi_1251", 1251), ("ANSI_1253", 1253), ("ANSI_1254", 1254), ("ANSI_1257", 1257), ("ANSI_1258", 1258), ("ANSI_874", 874), ("ANSI_932", 932),
                       ("ANSI_936", 936), ("ANSI_949", 949), ("ANSI_950", 950), ("ANSI_1361", 1361), ("DOS866", 866), ("dos437", 437), ("DOS932", 932), ("BIG5", 950), ("big5", 950), ("GB2312", 936),
                       ("KSC5601", 949), ("JOHAB", 1361), ("MACINTOSH", 10000), ("MAC-ROMAN", 10000), ("ASCII", 1252), ("8859_1", 28591), ("8859_5", 28595), ("ISO8859-15", 28605), ("CP1250", 1250),
                       ("UTF-8", 65001), ("  ANSI_1252 ", 1252), ("", 0), ("EI-TUNTUD", 0), ("ANSI_", 0)}
            Dim spec = c
            Dim actual = DxfSorter.Drawing.CodePageNumber(spec.Item1)
            If actual <> spec.Item2 Then Throw New Exception($"'{spec.Item1}' peab andma {spec.Item2}, andis {actual}")
        Next
    End Sub
    Private Sub CyrillicPositionTable()
        Dim d = Load(Encoding.GetEncoding(1251).GetBytes(PositionFixture("Поз.2 - 4шт.")))
        If d.Parts.Count <> 1 OrElse d.Parts(0).Name <> "2" OrElse d.Parts(0).Quantity <> 4 OrElse d.Parts(0).Status <> "Valmis" Then Throw New Exception("Kirillitsa positsioonitabel peab tuvastuma")
    End Sub
    Private Sub ExportFromCp1251()
        Dim d = Load(Encoding.GetEncoding(1251).GetBytes(Fixture("AC1015", "ANSI_1251", "Деталь-1")))
        Dim files = d.Export(Path.Combine(temp, "export-1251"), "", True)
        If Path.GetFileName(files(0)) <> "Деталь-1_2TK.dxf" Then Throw New Exception("Failinimi on vale: " & Path.GetFileName(files(0)))
        Dim reopened = netDxf.DxfDocument.Load(files(0))
        If reopened Is Nothing OrElse Not reopened.Entities.MTexts.Any(Function(t) t.Value.Contains("Деталь-1")) Then Throw New Exception("Infotekst peab väljundis kirillitsas säilima")
    End Sub
    Private Sub InvalidUtf8()
        Dim d = Load(Encoding.GetEncoding(1252).GetBytes(Fixture("AC1032", "ANSI_1252", "Õäöü-1")))
        If d.Parts(0).Name <> "Õäöü-1" Then Throw New Exception("Varu peab andma Windows-1252 teksti: " & d.Parts(0).Name)
        If Not d.Warnings.Any(Function(w) w.Contains("UTF-8")) Then Throw New Exception("Vigase UTF-8 korral peab olema hoiatus")
    End Sub
    Private Sub EverythingAtOnce()
        Dim text = Fixture("AC1032", "ANSI_1251", "Деталь-1").Replace(vbLf, vbCr) & vbCr & vbCr
        Dim d = Load(Bom.Concat(Encoding.GetEncoding(1251).GetBytes(text)).ToArray())
        If d.Parts(0).Name <> "Деталь-1" Then Throw New Exception("Nimi on vale: " & d.Parts(0).Name)
        d.Export(Path.Combine(temp, "export-combined"), "")
    End Sub

    Private Sub Check(name As String, test As Action)
        Try
            test()
        Catch ex As Exception
            failures.Add("  - " & name & ": " & ex.GetType().Name & ": " & ex.Message.Split(ChrW(10))(0))
        End Try
    End Sub
    Private Function Load(bytes As Byte()) As DxfSorter.Drawing
        Dim input = Path.Combine(temp, "input.dxf")
        File.WriteAllBytes(input, bytes)
        Return New DxfSorter.Drawing(input)
    End Function
    Private Sub AssertName(bytes As Byte(), expected As String)
        Dim d = Load(bytes)
        If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 5 Then Throw New Exception("Detail peab tuvastuma: " & String.Join(";", d.Parts.Select(Function(p) p.Name & "/" & p.Status)))
        If d.Parts(0).Name <> expected Then Throw New Exception("Nimi on '" & d.Parts(0).Name & "', oodati '" & expected & "'")
    End Sub
    Private Sub AssertRejected(bytes As Byte(), messagePart As String)
        Try
            Load(bytes)
        Catch ex As InvalidDataException When ex.Message.Contains(messagePart)
            Return
        End Try
        Throw New Exception("Fail peab tagasi lükkuma eestikeelse veaga ('" & messagePart & "')")
    End Sub
    Private Function Pairs(ParamArray values As String()) As String
        Return String.Join(vbLf, values) & vbLf
    End Function
    Private Function Header(version As String, codePage As String) As String
        Dim result = Pairs("0", "SECTION", "2", "HEADER")
        If version <> "" Then result &= Pairs("9", "$ACADVER", "1", version)
        If codePage <> "" Then result &= Pairs("9", "$DWGCODEPAGE", "3", codePage)
        Return result & Pairs("0", "ENDSEC")
    End Function
    Private Function Fixture(version As String, codePage As String, name As String) As String
        Return Header(version, codePage) & Pairs("0", "SECTION", "2", "ENTITIES") &
            Pairs("0", "LINE", "10", "0", "20", "0", "11", "100", "21", "0") &
            Pairs("0", "LINE", "10", "100", "20", "0", "11", "100", "21", "100") &
            Pairs("0", "LINE", "10", "100", "20", "100", "11", "0", "21", "100") &
            Pairs("0", "LINE", "10", "0", "20", "100", "11", "0", "21", "0") &
            Pairs("0", "CIRCLE", "10", "75", "20", "75", "40", "5") &
            Pairs("0", "MTEXT", "10", "20", "20", "20", "1", "QUANTITY=2\PPART_NAME=" & name & "\PTHICKNESS=5") &
            Pairs("0", "ENDSEC", "0", "EOF")
    End Function
    Private Function PositionFixture(label As String) As String
        Return Header("AC1015", "ANSI_1251") & Pairs("0", "SECTION", "2", "ENTITIES") &
            Pairs("0", "LINE", "8", "TABLE", "10", "-10", "20", "-1000", "11", "-10", "21", "200") &
            Pairs("0", "LINE", "8", "TABLE", "10", "110", "20", "-1000", "11", "110", "21", "200") &
            Pairs("0", "LWPOLYLINE", "8", "FRAME", "70", "1", "10", "0", "20", "0", "10", "100", "20", "0", "10", "100", "20", "80", "10", "0", "20", "80") &
            Pairs("0", "LWPOLYLINE", "8", "CUT", "70", "1", "10", "20", "20", "20", "10", "50", "20", "20", "10", "50", "20", "50", "10", "20", "20", "50") &
            Pairs("0", "CIRCLE", "8", "CUT", "10", "35", "20", "35", "40", "5") &
            Pairs("0", "TEXT", "8", "INFO", "10", "10", "20", "70", "40", "2.5", "1", label) &
            Pairs("0", "TEXT", "8", "TABLE", "10", "10", "20", "100", "40", "2.5", "1", "S=10") &
            Pairs("0", "ENDSEC", "0", "EOF")
    End Function
End Module
