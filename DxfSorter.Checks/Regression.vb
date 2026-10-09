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
                    For Each check In New Action() {Sub() DxfSorter.DxfPreparation.Describe(input), Sub() DxfSorter.DxfPreparation.NeedsNormalization(input)}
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
            If d.Parts(0).Status = "Valmis" Then Throw New Exception("Puuduv paksus ei tohi sobida")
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
            Try
                d = New DxfSorter.Drawing(input)
                Throw New Exception("INSERT peab andma veateate")
            Catch ex As InvalidDataException
            End Try
            Try
                DxfSorter.Drawing.SafeName("../escape")
                Throw New Exception("Kaustast väljumine peab olema keelatud")
            Catch ex As ArgumentException
            End Try
            Console.WriteLine("PASS: aukude seostamine, failinimi, vigane kogus, puuduv paksus, ebaselged sildid, INSERT ja keelatud failinimi.")
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub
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
