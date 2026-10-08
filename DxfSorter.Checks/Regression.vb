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
            Dim files = d.Export(Path.Combine(temp, "out"), "EM2746_")
            If Path.GetFileName(files(0)) <> "EM2746_5131+B_2TK.dxf" Then Throw New Exception("Vale failinimi")
            File.WriteAllText(input, Fixture("QUANTITY=1.5\PPART_NAME=TEST\PTHICKNESS=5"))
            d = New DxfSorter.Drawing(input)
            If d.Parts(0).Status = "Valmis" Then Throw New Exception("Murdarvuline kogus ei tohi sobida")
            File.WriteAllText(input, Fixture("QUANTITY=2\PPART_NAME=TEST"))
            d = New DxfSorter.Drawing(input)
            If d.Parts(0).Status = "Valmis" Then Throw New Exception("Puuduv paksus ei tohi sobida")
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
    Private Function Fixture(label As String) As String
        Return Pairs("0", "SECTION", "2", "HEADER", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") &
            Pairs("0", "LINE", "10", "0", "20", "0", "11", "100", "21", "0") &
            Pairs("0", "LINE", "10", "100", "20", "0", "11", "100", "21", "100") &
            Pairs("0", "LINE", "10", "100", "20", "100", "11", "0", "21", "100") &
            Pairs("0", "LINE", "10", "0", "20", "100", "11", "0", "21", "0") &
            Pairs("0", "CIRCLE", "10", "75", "20", "75", "40", "5") &
            Pairs("0", "MTEXT", "10", "20", "20", "20", "1", label) &
            Pairs("0", "ENDSEC", "0", "EOF")
    End Function
End Module
