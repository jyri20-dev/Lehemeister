Imports System.IO
Imports System.Text
Imports System.Threading.Tasks

' Katkise DXF-i eelkontroll (DxfStructureCheck): kood/väärtus paari piirilt lõigatud fail igas sektsioonis antakse
' kohe tagasi teatega "Fail on poolik", enne kui netDxf seda lugema hakkab (CLASSES/TABLES/BLOCKS/OBJECTS lõikes
' võib netDxf lõputult lugeda). Korrektne fail ilma 0/EOF-ita, EOF-ile järgnev rida ja lõpu tühjad read on lubatud.
Module StructureRegression
    Private ReadOnly Limit As TimeSpan = TimeSpan.FromSeconds(5)

    Public Sub Run()
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfSorter-structure-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            Dim full = CompleteDrawing()
            Dim lines = Encoding.UTF8.GetString(full).Replace(vbCr, "").Split(ChrW(10))
            Dim input = Path.Combine(temp, "cut.dxf")
            Dim cuts = 0
            For Each section In {"HEADER", "CLASSES", "TABLES", "BLOCKS", "ENTITIES", "OBJECTS"}
                Dim start = Array.FindIndex(lines, Function(line) line.Trim() = section)
                If start < 1 OrElse lines(start - 1).Trim() <> "2" Then Throw New Exception("Testjoonisel puudub sektsioon " & section)
                Dim finish = start
                While Not (lines(finish).Trim() = "0" AndAlso lines(finish + 1).Trim() = "ENDSEC") : finish += 1 : End While
                ' Lõige sektsiooni keskel paari piiril (paaride arv algusest on täisarv): netDxf-i jaoks kõige ohtlikum koht.
                Dim cut = (start - 1) + 2 * ((finish - start) \ 4)
                File.WriteAllText(input, String.Join(vbCrLf, lines.Take(cut)) & vbCrLf, New UTF8Encoding(False))
                ExpectIncomplete(section & ": eelkontroll", Sub() DxfSorter.DxfStructureCheck.Verify(File.ReadAllBytes(input)))
                ExpectIncomplete(section & ": eraldaja", Sub() GC.KeepAlive(New DxfSorter.Drawing(input)))
                ExpectIncomplete(section & ": siltide otsing", Sub() DxfSorter.Drawing.HasDetailLabels(input))
                ExpectIncomplete(section & ": ettevalmistuse vajadus", Sub() DxfSorter.DxfPreparation.NeedsNormalization(input))
                ExpectIncomplete(section & ": puhastaja", Sub() DxfSorter.DrawingCleaner.Analyze(input, New DxfSorter.CleaningOptions()))
                ExpectIncomplete(section & ": parandaja", Sub() DxfSorter.ContourRepair.Analyze(input, New DxfSorter.RepairOptions()))
                Dim prep = DxfSorter.DrawingPrepAnalysis.Analyze(input, Limit)
                If prep.ScaleState <> "Error" OrElse prep.TimedOut OrElse Not prep.ErrorText.Contains("poolik") Then Throw New Exception(section & ": mõõtkava analüüs peab andma kohe vea 'poolik', sai " & prep.ScaleState & " " & prep.ErrorText)
                cuts += 1
            Next
            ' Korrektne fail: ilma 0/EOF-ita, EOF-ile järgneva paaritu reaga ja lõpu tühjade ridadega loetakse nagu tavaline.
            Dim eof = Array.FindLastIndex(lines, Function(line) line.Trim() = "EOF")
            For Each sample In {(Name:="ilma 0/EOF-ita", Text:=String.Join(vbCrLf, lines.Take(eof - 1)) & vbCrLf),
                                 (Name:="EOF-ile järgneb paaritu rida", Text:=String.Join(vbCrLf, lines.Take(eof + 1)) & vbCrLf & "lisarida" & vbCrLf),
                                 (Name:="lõpus tühjad read", Text:=String.Join(vbCrLf, lines.Take(eof + 1)) & vbCrLf & vbCrLf & vbCrLf)}
                File.WriteAllText(input, sample.Text, New UTF8Encoding(False))
                DxfSorter.DxfStructureCheck.Verify(File.ReadAllBytes(input))
                Dim drawing As New DxfSorter.Drawing(input)
                If drawing.Parts.Count <> 1 OrElse drawing.Parts(0).Status <> "Valmis" OrElse drawing.Parts(0).EntityCount <> 5 Then Throw New Exception(sample.Name & ": eraldaja peab lugema detaili")
                If Not DxfSorter.Drawing.HasDetailLabels(input) Then Throw New Exception(sample.Name & ": silt peab leiduma")
                If DxfSorter.DrawingCleaner.Analyze(input, New DxfSorter.CleaningOptions With {.RemoveText = False}).KeptCount <> 6 Then Throw New Exception(sample.Name & ": puhastaja peab lugema 6 objekti")
                ' Kontuuride parandaja nõuab 0/EOF-i (1.3.0 reegel, ta kirjutab faili tagasi); EOF-i järel paaritu rida ja tühjad read ei sega teda.
                If sample.Name <> "ilma 0/EOF-ita" AndAlso DxfSorter.ContourRepair.Analyze(input, New DxfSorter.RepairOptions()).OpenEndpointsBefore <> 0 Then Throw New Exception(sample.Name & ": parandaja peab lugema suletud kontuurid")
            Next
            ExpectRejected("tühi fail", Array.Empty(Of Byte)(), "ENTITIES")
            ExpectRejected("ENDSEC ilma SECTION-ita", Encoding.ASCII.GetBytes("0" & vbLf & "ENDSEC" & vbLf & "0" & vbLf & "EOF" & vbLf), "ENDSEC")
            ExpectRejected("tühi rida keskel (nihkunud paar)", Encoding.ASCII.GetBytes("0" & vbLf & "SECTION" & vbLf & vbLf & "2" & vbLf & "ENTITIES" & vbLf & "0" & vbLf & "ENDSEC" & vbLf & "0" & vbLf & "EOF" & vbLf), "ei ole grupikood")
            ' UTF-8 tekstina loetud faili esimese rea BOM (U+FEFF) ei ole grupikoodi viga: täpne ettevalmistus loeb faili nii.
            If DxfSorter.DxfStructureCheck.UsableLineCount({ChrW(&HFEFF) & "  0", "SECTION", "  2", "ENTITIES", "  0", "ENDSEC", "  0", "EOF"}, 8) <> 8 Then Throw New Exception("BOM esimesel real: kõik 8 rida peavad olema loetavad")
            Console.WriteLine($"PASS: poolik DXF ({cuts} sektsiooni lõiget) antakse kohe tagasi eraldajas, siltide otsingus, ettevalmistuses, puhastajas, parandajas ja mõõtkava analüüsis; ilma EOF-ita, EOF-i järel paaritu reaga, lõpu tühjade ridadega ja esimese rea BOM-iga fail loetakse.")
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub

    ' Lugeja peab keelduma teatega "poolik" ajapiiri sees; hanguv lugeja jäetakse taustale ja kontroll kukub.
    Private Sub ExpectIncomplete(name As String, action As Action)
        Dim work = Task.Run(action)
        Try
            work.Wait(Limit)
        Catch ex As AggregateException
        End Try
        If Not work.IsCompleted Then Throw New Exception(name & ": lugemine ei lõppenud " & Limit.TotalSeconds & " s jooksul (poolik fail peab kohe tagasi lükkuma)")
        Dim failure = work.Exception?.GetBaseException()
        If failure Is Nothing Then Throw New Exception(name & ": poolik fail ei tohi olla loetav")
        If TypeOf failure IsNot InvalidDataException OrElse Not failure.Message.Contains(DxfSorter.DxfStructureCheck.IncompleteText) Then Throw New Exception(name & ": oodati teadet '" & DxfSorter.DxfStructureCheck.IncompleteText & "', sai " & failure.GetType().Name & ": " & failure.Message)
    End Sub

    Private Sub ExpectRejected(name As String, bytes As Byte(), messagePart As String)
        Try
            DxfSorter.DxfStructureCheck.Verify(bytes)
        Catch ex As InvalidDataException When ex.Message.Contains(messagePart)
            Return
        End Try
        Throw New Exception(name & ": eelkontroll peab keelduma ('" & messagePart & "')")
    End Sub

    ' Täielik DXF (HEADER, CLASSES, TABLES, BLOCKS, ENTITIES, OBJECTS) nagu CAD salvestab: ristkülik, auk, silt ja plokk.
    Private Function CompleteDrawing() As Byte()
        Dim document As New netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2018)
        For Each segment In {(0.0, 0.0, 100.0, 0.0), (100.0, 0.0, 100.0, 100.0), (100.0, 100.0, 0.0, 100.0), (0.0, 100.0, 0.0, 0.0)}
            document.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector2(segment.Item1, segment.Item2), New netDxf.Vector2(segment.Item3, segment.Item4)))
        Next
        document.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector3(75, 75, 0), 5))
        document.Entities.Add(New netDxf.Entities.MText("QUANTITY=2\PPART_NAME=S1\PTHICKNESS=5", New netDxf.Vector3(20, 20, 0), 3))
        Dim block As New netDxf.Blocks.Block("LOGO")
        block.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector3(0, 0, 0), 2))
        document.Blocks.Add(block)
        Using stream As New MemoryStream()
            document.Save(stream)
            Return stream.ToArray()
        End Using
    End Function
End Module
