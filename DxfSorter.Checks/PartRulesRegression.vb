Imports System.Globalization
Imports System.IO

' Jüri otsused 09.10.2026: detaili nime piirid (J4), paksuseta detailid (J6), mõõdud ja viited (J5),
' kattuvate joonte valik (J3a) ja silt augus (pesastussügavus). Kasutab ainult Drawing avalikku API-t.
Module PartRulesRegression
    Public Function Cases() As List(Of (Name As String, Run As Action(Of String)))
        Return New List(Of (Name As String, Run As Action(Of String))) From {
            ("nimi: 12 märki sobib, 13 ei sobi, teised salvestatakse", AddressOf NameLength),
            ("nimi: / ja \ -> -, muud keelatud märgid -> _, nimi muudetud-hoiatus", AddressOf ForbiddenCharacters),
            ("nimi: pärast asendust üle 12 märgi on veaolek", AddressOf LengthAfterReplacement),
            ("nimi: Windowsi reserveeritud nimed ja lõpu punkt", AddressOf ReservedNames),
            ("nimi: tabelirežiimis '/' -> '-', pikk nimi saab veaoleku", AddressOf PositionNames),
            ("nimi: ühe faili kirjutamise viga ei peata teisi", AddressOf OneFileFails),
            ("paksus: puudumisel kaust Paksuseta, väärtust ei valita", AddressOf MissingThickness),
            ("paksus: vigane paksus ja puuduv nimi või kogus jäävad veaoleku peale", AddressOf InvalidThickness),
            ("paksus: tabelirežiimis kaust Paksuseta", AddressOf PositionMissingThickness),
            ("paksus: väärtus märksõnast järgmisel real, tühi märksõna enne teist välja (sildi- ja tabelirežiim)", AddressOf ThicknessOnNextLine),
            ("mõõdud ja viited detaili kastis jäetakse vahele hoiatusega", AddressOf AnnotationsInBox),
            ("mõõt tabelirežiimi lahtris jäetakse vahele hoiatusega", AddressOf PositionAnnotation),
            ("paberiruum ja asukohata objekt ei lükka joonist tagasi", AddressOf PaperSpaceAndUnlocated),
            ("kattuvad jooned: väliskontuuril jääb välimine, avadel sisemine", AddressOf NearDuplicateOuterAndHoles),
            ("kattuvad kaared ja ringid: väliskontuuril välimine, avadel sisemine", AddressOf NearDuplicateArcsAndCircles),
            ("kattuvad jooned tabelirežiimis", AddressOf NearDuplicatePosition),
            ("silt augus: plaat ja ketas teise augus", AddressOf HoleLabelPlateAndDisc),
            ("silt augus: L-detail ja väike detail lovis", AddressOf HoleLabelLShape),
            ("silt augus: ring teise detaili augus", AddressOf HoleLabelRingInHole),
            ("silt augus: silt materjalis augu kasti nurgas ja kaks silti samas augus", AddressOf HoleLabelCornerAndTwins),
            ("silt augus: pilu ja kontsentrilised ringid", AddressOf HoleLabelSlotAndConcentric),
            ("silt augus: tsentrimärk augus", AddressOf HoleLabelCenterMark),
            ("silt augus: lahtine välimine kontuur, ümmargune auk, kahel kihil sama kontuur", AddressOf HoleLabelOpenAndTwice),
            ("silt augus: leht mitme sileda detailiga ja silt augus lehel", AddressOf HoleLabelSheet),
            ("silt augus: sile detail raamis, seib raamis, raam augudega detaili ümber", AddressOf HoleLabelFrames),
            ("segane tuvastus: segaste detailide loend ja märkus", AddressOf ChoiceFlags),
            ("kontuuri valik: raam üksiku detaili ümber -> vali sisemine", AddressOf ChooseInsideFrame),
            ("kontuuri valik: silt nelinurkses augus -> vali plaat", AddressOf ChoosePlateFromRectHole),
            ("kontuuri valik: L-lovi -> vali L, lovis olev detail jääb", AddressOf ChooseLShape),
            ("kontuuri valik: punktis kontuuri pole, kattuv kontuur, võõras silt", AddressOf ChooseRefusals),
            ("kontuuri valik: joonise geomeetria kuvamiseks", AddressOf ShapesForDisplay),
            ("kattuvad jooned: lahtised jooned detailis ei pööra valikut", AddressOf NearDuplicateWithOpenLines),
            ("kattuvad jooned: joonis meetrites", AddressOf NearDuplicateMeters),
            ("paksus: THICKNESS 5 ja THICKNESS:5 annavad paksuse, loetamatu väärtus on vigane", AddressOf ThicknessWithoutEquals),
            ("kontuuri valik: nime reeglid ja paksuseta käsitsi valitud detail", AddressOf ChooseNameRules),
            ("kontuuri valik: teine silt ei saa sama kontuuri, PartShapes(Nothing)", AddressOf ChooseOverlapAndNull),
            ("kontuuri valik: sildita saar augus (keermeauk) jääb detailile, võõra sildiga saar mitte", AddressOf ChooseKeepsUnlabelledIslands),
            ("kontuuri valik: toetamata objekt kontuuri kastis keelab valiku", AddressOf ChooseRefusesUnsupportedInBox),
            ("paberiruumi PART_NAME silt ei ole detaili silt", AddressOf PaperSpaceLabelIgnored),
            ("segane detail: nimeprobleem on märkuses juba enne klõpsu", AddressOf ChoiceNameNote),
            ("rikutud fail: ebareaalselt suur koordinaat annab eestikeelse teate", AddressOf HugeCoordinate),
            ("CAD-ettevalmistus avaneb toetamata objekti või puuduva kontuuri pärast, mitte nime, koguse, paksuse ega ebaselge seose pärast", AddressOf PreparationOnlyForUnsupported)}
    End Function

    Public Sub Run()
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfSorter-rules-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            For Each c In Cases()
                c.Run(temp)
            Next
            Console.WriteLine("PASS: nimi (12 märki, keelatud märgid, reserveeritud nimed), paksuseta detailid, mõõdud ja viited, sisemine duplikaat, silt augus (pesastussügavus).")
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub

    ' ---- J4: nimed ----

    Private Sub NameLength(temp As String)
        Dim d = Load(temp, NamedParts("ABCDEFGHIJKL", "ABCDEFGHIJKLM", "SHORT", "ABCDEFGHIJKLMNO"))
        Dim byName = d.Parts.ToDictionary(Function(p) p.Name)
        If byName("ABCDEFGHIJKL").Status <> "Valmis" OrElse byName("SHORT").Status <> "Valmis" Then Throw New Exception("12 märgi pikkune nimi ja lühike nimi peavad sobima")
        For Each longName In {"ABCDEFGHIJKLM", "ABCDEFGHIJKLMNO"}
            Dim part = byName(longName)
            If part.Status = "Valmis" OrElse Not part.Status.Contains(longName.Length.ToString(CultureInfo.InvariantCulture)) OrElse Not part.Status.Contains("12") Then Throw New Exception("Üle 12 märgi nimega detail peab saama veaoleku, mis nimetab pikkuse ja piiri: " & part.Status)
        Next
        Dim files = d.Export(Path.Combine(temp, "out-len"), "")
        Dim names = files.Select(Function(f) Path.GetFileName(f)).OrderBy(Function(n) n).ToList()
        If names.Count <> 2 OrElse names(0) <> "ABCDEFGHIJKL_1TK.dxf" OrElse names(1) <> "SHORT_1TK.dxf" Then Throw New Exception("Salvestada tuleb ainult sobiva nimega detailid, nime muutmata: " & String.Join(", ", names))
        If d.Warnings.Any(Function(w) w.StartsWith("Nimi muudetud") OrElse w.StartsWith("Failinimi muudetud")) Then Throw New Exception("Nime ei tohi vaikselt muuta")
        If Not d.Warnings.Any(Function(w) w.Contains("ABCDEFGHIJKLM") AndAlso w.Contains("ei sobi")) Then Throw New Exception("Sobimatu nime kohta peab olema hoiatus")
    End Sub

    Private Sub ForbiddenCharacters(temp As String)
        Dim input = {"A/B", "C\D", "E:F", "G*H", "I?J", "K""L", "M<N", "O>P", "Q|R", "S" & vbTab & "T"}
        Dim expected = {"A-B", "C-D", "E_F", "G_H", "I_J", "K_L", "M_N", "O_P", "Q_R", "S_T"}
        Dim d = Load(temp, NamedParts(input.Concat({"GOOD"}).ToArray()))
        For i = 0 To input.Length - 1
            Dim p = d.Parts(i)
            If p.Status <> "Valmis" OrElse p.Name <> expected(i) OrElse p.OriginalName <> input(i) Then Throw New Exception("Nimi '" & input(i) & "' peab muutuma '" & expected(i) & "' (oli '" & p.Name & "', " & p.Status & ")")
            If Not d.Warnings.Any(Function(w) w.StartsWith("Nimi muudetud:") AndAlso w.Contains(p.Name) AndAlso w.Contains("->")) Then Throw New Exception("Nime muutmise kohta peab olema hoiatus 'algne -> uus': " & input(i))
        Next
        If d.Parts(10).Status <> "Valmis" OrElse d.Parts(10).OriginalName IsNot Nothing Then Throw New Exception("Hea nime ei tohi muuta")
        If d.Export(Path.Combine(temp, "out-chars"), "").Count <> 11 Then Throw New Exception("Kõik asendatud nimedega detailid peavad salvestuma")
    End Sub

    ' Asendus ei päästa üle 12 märgi nime: veaolek, mis nimetab pikkuse; 12 märki asenduse järel sobib.
    Private Sub LengthAfterReplacement(temp As String)
        Dim d = Load(temp, NamedParts("ABCDEFGHIJ/L", "ABCDEFGHIJK/M", "ABC:EFGHIJKLMN"))
        If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).Name <> "ABCDEFGHIJ-L" Then Throw New Exception("12-märgine nimi asenduse järel sobib: " & d.Parts(0).Status)
        For Each i In {1, 2}
            If d.Parts(i).Status = "Valmis" OrElse Not d.Parts(i).Status.Contains("13") AndAlso Not d.Parts(i).Status.Contains("14") OrElse Not d.Parts(i).Status.Contains("lubatud 12") Then Throw New Exception("Asenduse järel üle 12 märgi nimi peab saama veaoleku: " & d.Parts(i).Status)
        Next
        If d.Export(Path.Combine(temp, "out-after"), "").Count <> 1 Then Throw New Exception("Salvestada tuleb ainult sobiv detail")
    End Sub

    Private Sub ReservedNames(temp As String)
        Dim bad = {"CON", "nul", "com1", "LPT9", "PRN.1", "dot.", "Aux"}
        Dim d = Load(temp, NamedParts(bad.Concat({"COM10", "GOOD"}).ToArray()))
        For Each p In d.Parts.Where(Function(x) bad.Contains(x.Name))
            If p.Status = "Valmis" Then Throw New Exception("Reserveeritud nimi või lõpu punkt peab andma veaolekus detaili: " & p.Name)
        Next
        If d.Parts.Any(Function(p) {"COM10", "GOOD"}.Contains(p.Name) AndAlso p.Status <> "Valmis") Then Throw New Exception("COM10 ei ole reserveeritud ja GOOD on hea nimi")
        If d.Export(Path.Combine(temp, "out-reserved"), "", includeQuantity:=False).Count <> 2 Then Throw New Exception("Reserveeritud nimedega detaile ei tohi salvestada, ülejäänud tuleb")
    End Sub

    Private Sub PositionNames(temp As String)
        Dim d = Load(temp, PositionFixture("Поз.02/16 - 2шт.", "S=10"))
        If d.Parts(0).Name <> "02-16" OrElse d.Parts(0).Status <> "Valmis" Then Throw New Exception("Tabelirežiimi '/' -> '-' peab jääma alles")
        d = Load(temp, PositionFixture("Поз.123456789/12345 - 2шт.", "S=10"))
        If d.Parts(0).Status = "Valmis" OrElse Not d.Parts(0).Status.Contains("15") Then Throw New Exception("Pärast '/' asendamist üle 12 märgi nimi peab saama veaoleku: " & d.Parts(0).Status)
    End Sub

    ' Ühe faili kirjutamine ebaõnnestub (sihtfaili nime all on kaust): ainult see detail saab vea, teised salvestatakse.
    Private Sub OneFileFails(temp As String)
        Dim d = Load(temp, NamedParts("FIRST", "SECOND", "THIRD"))
        Dim folder = Path.Combine(temp, "out-oserror")
        Directory.CreateDirectory(Path.Combine(folder, "5mm", "SECOND_1TK.dxf"))
        Dim files = d.Export(folder, "")
        If files.Count <> 2 OrElse Not files.Any(Function(f) f.EndsWith("FIRST_1TK.dxf")) OrElse Not files.Any(Function(f) f.EndsWith("THIRD_1TK.dxf")) Then Throw New Exception("Ühe faili viga ei tohi teisi peatada (salvestati " & files.Count & ")")
        If files.Any(Function(f) Not File.Exists(f)) Then Throw New Exception("Salvestatud failid peavad alles jääma")
        Dim second = d.Parts.Single(Function(p) p.Name = "SECOND")
        If second.Status = "Valmis" OrElse Not second.Status.Contains("Salvestamine ebaõnnestus") OrElse Not d.Warnings.Any(Function(w) w.Contains("SECOND") AndAlso w.Contains("salvestamine ebaõnnestus")) Then Throw New Exception("Ebaõnnestunud detail peab saama veaoleku ja hoiatuse: " & second.Status)
    End Sub

    ' ---- J6: paksus ----

    Private Sub MissingThickness(temp As String)
        Dim input = Path.Combine(temp, "thickness.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "NoTh", "QUANTITY=2\PPART_NAME=NoTh"), RectXY(200, 0, 300, 60), Label(250, 30, "WithTh", "QUANTITY=1\PPART_NAME=WithTh\PTHICKNESS=8")))
        Dim d As New DxfSorter.Drawing(input)
        Dim noTh = d.Parts.Single(Function(p) p.Name = "NoTh")
        If noTh.Status <> "Valmis" OrElse noTh.Thickness IsNot Nothing OrElse noTh.Quantity <> 2 Then Throw New Exception("Paksuseta detail peab olema valmis, paksus puudub (vaikimisi ei valita): " & noTh.Status & "/" & noTh.Thickness)
        If Not d.Warnings.Any(Function(w) w.Contains("Paksus puudub") AndAlso w.Contains("NoTh") AndAlso w.Contains("Paksuseta")) Then Throw New Exception("Paksuse puudumise kohta peab olema märge")
        Dim files = d.Export(Path.Combine(temp, "out-thickness"), "")
        Dim folders = files.Select(Function(f) Path.GetFileName(Path.GetDirectoryName(f))).OrderBy(Function(n) n).ToList()
        If folders.Count <> 2 OrElse folders(0) <> "8mm" OrElse folders(1) <> "Paksuseta" Then Throw New Exception("Kaustad peavad olema 8mm ja Paksuseta: " & String.Join(", ", folders))
        If Not File.Exists(Path.Combine(temp, "out-thickness", "Paksuseta", "NoTh_2TK.dxf")) Then Throw New Exception("Paksuseta detail peab olema kaustas Paksuseta")
        ' tühi väärtus loetakse puuduvaks
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "Empty", "QUANTITY=1\PPART_NAME=Empty\PTHICKNESS=")))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).Thickness IsNot Nothing Then Throw New Exception("Tühi THICKNESS= loetakse puuduvaks")
        ' tühi THICKNESS= sildi keskel: järgmise rea tekst ei ole paksus
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "MidA", "PART_NAME=MidA\PTHICKNESS=\PQUANTITY=2"), RectXY(200, 0, 300, 60), Label(250, 30, "MidB", "QUANTITY=3\PPART_NAME=MidB\PTHICKNESS=\PMATERIAL=ms")))
        d = New DxfSorter.Drawing(input)
        If d.Parts.Any(Function(p) p.Status <> "Valmis" OrElse p.Thickness IsNot Nothing) Then Throw New Exception("Tühi THICKNESS= sildi keskel loetakse puuduvaks, mitte järgmise rea tekstiks: " & String.Join(" / ", d.Parts.Select(Function(p) p.Name & ": " & p.Status)))
    End Sub

    ' Rikutud fail (nt DWG biti ümberpööramine): koordinaat üle Int64 piiri ei tohi anda ingliskeelset OverflowException-it.
    Private Sub HugeCoordinate(temp As String)
        Dim input = Path.Combine(temp, "huge.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), LabelXY(50, 30, "Huge"), LineXY(0, 0, 1.5E+300, 0)))
        Try
            Dim unused = New DxfSorter.Drawing(input)
            Throw New Exception("Ebareaalselt suur koordinaat peab andma selge veateate")
        Catch ex As InvalidDataException
            If Not ex.Message.Contains("koordinaat") Then Throw New Exception("Veateade peab nimetama koordinaati: " & ex.Message)
        End Try
    End Sub

    ' Peaaken avab enne eraldamist CAD-ettevalmistuse (NeedsPreparationForExtraction) ainult siis, kui see võib detaili olekut muuta:
    ' toetamata objekt detaili kastis, lahtris või kontuurina, asukohata toetamata objekt või puuduv kontuur, lahtri raam või lõikekiht
    ' (SPLINE või plokk). Nime, koguse, paksuse, mitme sildi ega ebaselge seose olekut ettevalmistus ei muuda. Igal joonisel on
    ' ettevalmistust vajav objekt.
    Private Sub PreparationOnlyForUnsupported(temp As String)
        Dim input = Path.Combine(temp, "preparation-status.dxf")
        Dim far = Pairs("0", "SPLINE", "8", "CUT", "10", "1000", "20", "1000")
        Dim other = RectXY(200, 0, 300, 60) & LabelXY(250, 30, "Ok")
        ' PositionFixture-i lahtri raam ning lõikekontuur koos auguga (plokiks asendamiseks)
        Dim frame = Pairs("0", "LWPOLYLINE", "8", "FRAME", "70", "1", "10", "0", "20", "0", "10", "100", "20", "0", "10", "100", "20", "80", "10", "0", "20", "80")
        Dim cut = Pairs("0", "LWPOLYLINE", "8", "CUT", "70", "1", "10", "20", "20", "20", "10", "50", "20", "20", "10", "50", "20", "50", "10", "20", "20", "50") & Pairs("0", "CIRCLE", "8", "CUT", "10", "35", "20", "35", "40", "5")
        If Not PositionFixture("Pos 2", "").Contains(frame & cut) Then Throw New Exception("Eeltingimus: PositionFixture-i raam ja lõikekontuur on muutunud")
        Dim cases As New List(Of (What As String, Content As String, Status As String, Expected As Boolean)) From {
            ("vigane paksus", Doc(RectXY(0, 0, 100, 60), Label(50, 30, "Bad", "QUANTITY=1\PPART_NAME=Bad\PTHICKNESS=abc"), far), "Paksus on vigane", False),
            ("puuduv kogus", Doc(RectXY(0, 0, 100, 60), Label(50, 30, "NoQty", "PART_NAME=NoQty\PTHICKNESS=5"), far), "Puudulik nimi või kogus", False),
            ("liiga pikk nimi", Doc(RectXY(0, 0, 100, 60), LabelXY(50, 30, "ABCDEFGHIJKLM"), far), "Nimi ei sobi", False),
            ("silt nelinurkses augus", Doc(RectXY(0, 0, 100, 60), RectXY(30, 20, 70, 40), LabelXY(50, 30, "Plate"), far), "Silt asub kontuuris", False),
            ("kaks silti ühes kontuuris", Doc(RectXY(0, 0, 100, 60), LabelXY(25, 30, "A"), LabelXY(75, 30, "B"), far), "Kontuuri sees on mitu infoteksti", False),
            ("tabelirežiim: vigane paksus", PositionFixture("Pos 2 - 2TK Paksus=abc", "", Pairs("0", "SPLINE", "8", "INFO", "10", "500", "20", "500")), "Positsiooni paksus on vigane", False),
            ("SPLINE detaili kastis", Doc(RectXY(0, 0, 100, 60), LabelXY(50, 30, "S1"), Pairs("0", "SPLINE", "8", "CUT", "10", "20", "20", "10")), "Detaili kastis on toetamata objekt", True),
            ("kõver polüjoon on detaili kontuur", Doc(Pairs("0", "LWPOLYLINE", "70", "1", "10", "0", "20", "0", "42", "0.5", "10", "100", "20", "0", "10", "100", "20", "60", "10", "0", "20", "60"), LabelXY(50, 30, "Bulge"), other), "Detaili kontuur on toetamata objekt", True),
            ("suletud SPLINE on detaili kontuur", Doc(Pairs("0", "SPLINE", "8", "CUT", "70", "1", "10", "0", "20", "0", "10", "100", "20", "0", "10", "100", "20", "60", "10", "0", "20", "60"), LabelXY(50, 30, "Spl"), other), "Infoteksti ümber ei leitud kontuuri", True),
            ("asukohata SPLINE", Doc(RectXY(0, 0, 100, 60), LabelXY(50, 30, "U1"), Pairs("0", "SPLINE", "8", "CUT")), "Joonisel on toetamata objekt", True),
            ("tabelirežiim: lõikekihi SPLINE lahtris", PositionFixture("Pos 2 - 2TK", "S=5", Pairs("0", "SPLINE", "8", "CUT", "10", "30", "20", "30")), "Lahtris on toetamata objekt", True),
            ("tabelirežiim: asukohata SPLINE lõikekihil", PositionFixture("Pos 2 - 2TK", "S=5", Pairs("0", "SPLINE", "8", "CUT")), "Lõikekihil on toetamata kontuur", True),
            ("tabelirežiim: pööratud tasandiga ring lahtris", PositionFixture("Pos 2 - 2TK", "S=5", Pairs("0", "CIRCLE", "8", "CUT", "10", "40", "20", "40", "40", "3", "230", "-1")), "Lahtris on kaldtasandi kontuur", True),
            ("tabelirežiim: lahtri raam on plokk", PositionFixture("Pos 2 - 2TK", "S=5").Replace(frame, Pairs("0", "INSERT", "8", "FRAME", "2", "RAAM", "10", "0", "20", "0")), "Positsiooni ümber ei leitud tabelilahtri raami", True),
            ("tabelirežiim: lõikekontuur on plokk", PositionFixture("Pos 2 - 2TK", "S=5").Replace(cut, Pairs("0", "INSERT", "8", "CUT", "2", "DETAIL", "10", "20", "20", "20")), "Lõikekontuuride kihti ei saanud üheselt tuvastada", True)}
        For Each c In cases
            File.WriteAllText(input, c.Content)
            Dim d As New DxfSorter.Drawing(input)
            If Not d.Parts.Any(Function(p) p.Status.StartsWith(c.Status, StringComparison.Ordinal)) Then Throw New Exception(c.What & ": eeltingimus, oodati olekut '" & c.Status & "', sai " & String.Join(" / ", d.Parts.Select(Function(p) p.Status)))
            If Not DxfSorter.DxfPreparation.NeedsNormalization(input) Then Throw New Exception(c.What & ": eeltingimus, joonisel peab olema ettevalmistust vajav objekt")
            If DxfSorter.DxfPreparation.NeedsPreparationForExtraction(input) <> c.Expected Then Throw New Exception(c.What & ": CAD-ettevalmistus " & If(c.Expected, "peab avanema", "ei tohi avaneda") & " olekuga '" & c.Status & "'")
        Next
    End Sub

    Private Sub InvalidThickness(temp As String)
        Dim input = Path.Combine(temp, "invalid-thickness.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "Bad", "QUANTITY=1\PPART_NAME=Bad\PTHICKNESS=abc")))
        If New DxfSorter.Drawing(input).Parts(0).Status = "Valmis" Then Throw New Exception("Vigane paksus ('abc') ei tohi saada paksuseta detailiks")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "Zero", "QUANTITY=1\PPART_NAME=Zero\PTHICKNESS=0")))
        If New DxfSorter.Drawing(input).Parts(0).Status = "Valmis" Then Throw New Exception("Paksus 0 on vigane")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "NoQty", "PART_NAME=NoQty\PTHICKNESS=5")))
        If New DxfSorter.Drawing(input).Parts(0).Status = "Valmis" Then Throw New Exception("Kogus on kohustuslik")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "x", "QUANTITY=1\PPART_NAME=\PTHICKNESS=5")))
        If New DxfSorter.Drawing(input).Parts(0).Status = "Valmis" Then Throw New Exception("Nimi on kohustuslik")
    End Sub

    Private Sub PositionMissingThickness(temp As String)
        Dim d = Load(temp, PositionFixture("Pos 2 - 4 pcs", ""))
        Dim p = d.Parts(0)
        If p.Status <> "Valmis" OrElse p.Thickness IsNot Nothing OrElse p.Quantity <> 4 Then Throw New Exception("Tabelirežiimis puuduv paksus: detail on valmis ilma paksuseta: " & p.Status)
        If Not d.Warnings.Any(Function(w) w.Contains("Paksus puudub")) Then Throw New Exception("Paksuse puudumise kohta peab olema märge")
        Dim files = d.Export(Path.Combine(temp, "out-pos-thickness"), "")
        If files.Count <> 1 OrElse Path.GetFileName(Path.GetDirectoryName(files(0))) <> "Paksuseta" Then Throw New Exception("Paksuseta positsioon peab minema kausta Paksuseta")
        d = Load(temp, PositionFixture("Pos 2 - 4 pcs S=0", ""))
        If d.Parts(0).Status = "Valmis" Then Throw New Exception("Vigane paksus (S=0) ei tohi saada paksuseta detailiks")
    End Sub

    ' Väärtus märksõnast järgmisel real (MTEXT \P, ka tühja rea või tühikute järel) on paksus nagu 1.3.0-s. Tühi on märksõna ainult siis,
    ' kui talle ei järgne arv: rea lõpus, teksti lõpus või enne järgmist välja ("Paksuseta"). Arvuna algav vigane väärtus jääb veaks.
    Private Sub ThicknessOnNextLine(temp As String)
        Dim input = Path.Combine(temp, "thickness-next-line.dxf")
        Dim labelCases As New List(Of (Text As String, Thickness As String)) From {
            ("QUANTITY=2\PPART_NAME=N1\PTHICKNESS=\P5", "5"),
            ("QUANTITY=2\PPART_NAME=N2\PPAKSUS:\P5 mm", "5"),
            ("QUANTITY=2\PPART_NAME=N3\PTHICKNESS= \P\P 2,5", "2.5"),
            ("PART_NAME=N4\PTHICKNESS=\PQUANTITY=2", Nothing),
            ("QUANTITY=2\PPART_NAME=N5\PTHICKNESS=", Nothing),
            ("PART_NAME=N6\PTHICKNESS=\PMATERIAL=S355\PQUANTITY=2", Nothing)}
        For Each c In labelCases
            File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "N", c.Text)))
            Dim p = New DxfSorter.Drawing(input).Parts(0)
            If p.Status <> "Valmis" OrElse p.Quantity <> 2 OrElse Not String.Equals(p.Thickness, c.Thickness, StringComparison.Ordinal) Then Throw New Exception("Sildirežiim '" & c.Text & "': oodati Valmis, kogus 2, paksus " & If(c.Thickness, "puudub") & "; sai " & p.Status & "/" & p.Quantity & "/" & If(p.Thickness, "puudub"))
        Next
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "N7", "QUANTITY=2\PPART_NAME=N7\PTHICKNESS=\P5x")))
        If Not New DxfSorter.Drawing(input).Parts(0).Status.StartsWith("Paksus on vigane", StringComparison.Ordinal) Then Throw New Exception("Järgmisel real vigane arv (5x) on vigane paksus nagu samal real")
        Dim positionCases As New List(Of (Text As String, Thickness As String)) From {
            ("Pos 2 - 2TK\PTHICKNESS=\P5", "5"),
            ("Pos 2 - 2TK\PPAKSUS:\P5 mm", "5"),
            ("Pos 2\PTHICKNESS=\PQUANTITY=2", Nothing),
            ("Pos 2 - 2TK\PTHICKNESS=", Nothing)}
        For Each c In positionCases
            Dim p = Load(temp, PositionFixture(c.Text, "")).Parts(0)
            If p.Status <> "Valmis" OrElse p.Name <> "2" OrElse p.Quantity <> 2 OrElse Not String.Equals(p.Thickness, c.Thickness, StringComparison.Ordinal) Then Throw New Exception("Tabelirežiim '" & c.Text & "': oodati Valmis, kogus 2, paksus " & If(c.Thickness, "puudub") & "; sai " & p.Status & "/" & p.Quantity & "/" & If(p.Thickness, "puudub"))
        Next
    End Sub

    ' ---- J5: toetamata objektid ----

    Private Sub AnnotationsInBox(temp As String)
        Dim parts = RectXY(0, 0, 100, 60) & CircleXY(50, 30, 10) & LabelXY(70, 45, "A") & RectXY(200, 0, 300, 60) & CircleXY(250, 30, 10) & LabelXY(270, 45, "B")
        Dim input = Path.Combine(temp, "annotations.dxf")
        For Each extra In {Pairs("0", "DIMENSION", "8", "MOOT", "10", "0", "20", "-15", "11", "50", "21", "-15", "13", "0", "23", "0", "14", "100", "24", "0"),
                           Pairs("0", "LEADER", "8", "MOOT", "10", "20", "20", "20", "10", "40", "20", "40"),
                           Pairs("0", "MLEADER", "8", "MOOT", "10", "20", "20", "20"),
                           Pairs("0", "TOLERANCE", "8", "MOOT", "10", "30", "20", "30"),
                           Pairs("0", "POINT", "8", "MOOT", "10", "50", "20", "30")}
            File.WriteAllText(input, Doc(parts, extra))
            Dim d As New DxfSorter.Drawing(input)
            Dim kind = extra.Split(ChrW(10))(1)
            If d.Parts.Any(Function(p) p.Status <> "Valmis" OrElse p.EntityCount <> 5) Then Throw New Exception(kind & " detaili kastis peab olema vahele jäetud, detail jääb valmis: " & String.Join("; ", d.Parts.Select(Function(p) p.Name & "=" & p.Status)))
            If Not d.Warnings.Any(Function(w) w.Contains(kind) AndAlso w.Contains("MOOT") AndAlso w.Contains("vahele")) Then Throw New Exception(kind & " vahelejätmise hoiatus peab nimetama tüübi ja kihi")
            Dim files = d.Export(Path.Combine(temp, "out-ann-" & kind), "")
            If files.Count <> 2 OrElse files.Any(Function(f) netDxf.DxfDocument.Load(f).Entities.All.Count() <> 5) Then Throw New Exception(kind & " ei tohi lõikesse sattuda")
        Next
        ' geomeetriat kandev toetamata objekt annab veaoleku ainult sellele detailile
        File.WriteAllText(input, Doc(parts, Pairs("0", "HATCH", "8", "FILL", "10", "0", "20", "0", "10", "270", "20", "30")))
        Dim hatch As New DxfSorter.Drawing(input)
        Dim b = hatch.Parts.Single(Function(p) p.Name = "B")
        If b.Status = "Valmis" OrElse Not b.Status.Contains("HATCH") OrElse Not b.Status.Contains("FILL") OrElse hatch.Parts.Single(Function(p) p.Name = "A").Status <> "Valmis" Then Throw New Exception("HATCH detaili kastis: veaolek ainult sellele detailile, teates tüüp ja kiht: " & b.Status)
    End Sub

    Private Sub PositionAnnotation(temp As String)
        Dim d = Load(temp, PositionFixture("Pos 2 - 4 pcs", "S=10", Pairs("0", "DIMENSION", "8", "CUT", "10", "30", "20", "30", "11", "40", "21", "30")))
        If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 2 Then Throw New Exception("Lahtris olev mõõt peab olema vahele jäetud: " & d.Parts(0).Status)
        If Not d.Warnings.Any(Function(w) w.Contains("DIMENSION") AndAlso w.Contains("vahele")) Then Throw New Exception("Mõõdu vahelejätmise hoiatus puudub")
    End Sub

    Private Sub PaperSpaceAndUnlocated(temp As String)
        Dim parts = RectXY(0, 0, 100, 60) & LabelXY(70, 45, "A") & RectXY(200, 0, 300, 60) & LabelXY(270, 45, "B")
        Dim input = Path.Combine(temp, "paper.dxf")
        File.WriteAllText(input, Doc(parts, Pairs("0", "LINE", "67", "     1", "8", "VP", "10", "50", "20", "30", "11", "90", "21", "40")))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Any(Function(p) p.Status <> "Valmis") OrElse Not d.Warnings.Any(Function(w) w.Contains("Paberiruum") AndAlso w.Contains("1 x LINE")) Then Throw New Exception("Paberiruumi objekt: detailid valmis ja hoiatus, mis nimetab tüübi")
        ' Paigutuse vaateaken (VIEWPORT) on igal paigutusel ja ei kanna geomeetriat: sellest ei tehta hoiatust.
        File.WriteAllText(input, Doc(parts, Pairs("0", "VIEWPORT", "67", "     1", "8", "VP", "10", "50", "20", "30", "40", "180", "41", "120")))
        Dim viewport As New DxfSorter.Drawing(input)
        If viewport.Parts.Any(Function(p) p.Status <> "Valmis") OrElse viewport.Warnings.Any(Function(w) w.Contains("Paberiruum") OrElse w.Contains("VIEWPORT")) Then Throw New Exception("Paigutuse vaateaken ei tohi anda hoiatust: " & String.Join(" | ", viewport.Warnings))
        File.WriteAllText(input, Doc(parts, Pairs("0", "3DSOLID", "8", "SOLIDS")))
        Dim solid As DxfSorter.Drawing = Nothing
        Try
            solid = New DxfSorter.Drawing(input)
        Catch ex As InvalidDataException
            Throw New Exception("Asukohata objekt ei tohi kogu joonist tagasi lükata: " & ex.Message)
        End Try
        If solid.Parts.Any(Function(p) p.Status = "Valmis") OrElse Not solid.Parts.All(Function(p) p.Status.Contains("3DSOLID") AndAlso p.Status.Contains("SOLIDS")) Then Throw New Exception("Asukohata objekt: detailid veaolekus, mis nimetab tüübi ja kihi")
    End Sub

    ' ---- J3a: kattuvatest joontest jääb materjali rohkem säilitav ----

    Private Function Exported(d As DxfSorter.Drawing, temp As String, name As String) As netDxf.DxfDocument
        Return netDxf.DxfDocument.Load(d.Export(Path.Combine(temp, name), "")(0))
    End Function

    Private Function Near4(v As Double, w As Double) As Boolean
        Return Math.Abs(v - w) < 0.0001
    End Function

    Private Sub NearDuplicateOuterAndHoles(temp As String)
        Dim input = Path.Combine(temp, "near.dxf")
        ' kahekordne väliskontuur (sirged): välimine (nihe väljapoole) jääb, sisemine kustub
        Dim outer = LineXY(0, -0.004, 100, -0.004) & LineXY(100.004, 0, 100.004, 60) & LineXY(100, 60.004, 0, 60.004) & LineXY(-0.004, 60, -0.004, 0)
        For Each outerFirst In {True, False}
            Dim rect = RectXY(0, 0, 100, 60)
            File.WriteAllText(input, Doc(If(outerFirst, outer & rect, rect & outer), LabelXY(50, 30, "Near")))
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 4 Then Throw New Exception("Kahekordne väliskontuur: 4 lõiku, aga on " & d.Parts(0).EntityCount)
            Dim lines = Exported(d, temp, "out-outer-" & outerFirst.ToString()).Entities.Lines.ToList()
            If lines.Count <> 4 OrElse Not lines.Any(Function(l) Near4(l.StartPoint.Y, -0.004) AndAlso Near4(l.EndPoint.Y, -0.004)) OrElse Not lines.Any(Function(l) Near4(l.StartPoint.X, 100.004) AndAlso Near4(l.EndPoint.X, 100.004)) OrElse
               Not lines.Any(Function(l) Near4(l.StartPoint.Y, 60.004) AndAlso Near4(l.EndPoint.Y, 60.004)) OrElse Not lines.Any(Function(l) Near4(l.StartPoint.X, -0.004) AndAlso Near4(l.EndPoint.X, -0.004)) Then
                Throw New Exception("Väliskontuuril peab jääma välimine joon (järjestus: välimine enne = " & outerFirst.ToString() & ")")
            End If
        Next
        ' sissepoole nihutatud duplikaat on sisemine ja kustub, ükskõik kumb on failis hilisem
        File.WriteAllText(input, Doc(LineXY(0, 0.004, 100, 0.004), RectXY(0, 0, 100, 60), LabelXY(50, 30, "Inner")))
        Dim inner As New DxfSorter.Drawing(input)
        Dim innerLines = Exported(inner, temp, "out-inner").Entities.Lines.ToList()
        If innerLines.Count <> 4 OrElse innerLines.Any(Function(l) Near4(l.StartPoint.Y, 0.004) AndAlso Near4(l.EndPoint.Y, 0.004)) Then Throw New Exception("Väliskontuuri sissepoole nihutatud duplikaat peab kustuma")
        ' kahekordne nelinurkne ava: sisemine (väiksem) ava jääb, väline kustub
        Dim big = RectXY(19.996, 39.996, 35.004, 45.004), small = RectXY(20, 40, 35, 45)
        For Each bigFirst In {True, False}
            File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), If(bigFirst, big & small, small & big), LabelXY(70, 20, "Slot")))
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 8 Then Throw New Exception("Kahekordne nelinurkne ava: 4 + 4 lõiku, aga on " & d.Parts(0).EntityCount)
            Dim holeLines = Exported(d, temp, "out-hole-" & bigFirst.ToString()).Entities.Lines.Where(Function(l) l.StartPoint.X > 10 AndAlso l.StartPoint.X < 40 AndAlso l.StartPoint.Y > 30 AndAlso l.StartPoint.Y < 50 AndAlso l.EndPoint.X < 40 AndAlso l.EndPoint.Y > 30 AndAlso l.EndPoint.Y < 50).ToList()
            If holeLines.Count <> 4 OrElse holeLines.Any(Function(l) Near4(l.StartPoint.X, 19.996) OrElse Near4(l.EndPoint.X, 19.996) OrElse Near4(l.StartPoint.X, 35.004) OrElse Near4(l.EndPoint.X, 35.004) OrElse Near4(l.StartPoint.Y, 39.996) OrElse Near4(l.EndPoint.Y, 45.004)) Then
                Throw New Exception("Nelinurkse ava duplikaadist peab jääma sisemine (väiksem) ava (suurem enne = " & bigFirst.ToString() & ")")
            End If
        Next
        ' täpne duplikaat: vahet pole, üks jääb
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), RectXY(0, 0, 100, 60), LabelXY(50, 30, "Exact")))
        Dim exact As New DxfSorter.Drawing(input)
        If exact.Parts(0).EntityCount <> 4 OrElse Not exact.Warnings.Any(Function(w) w.Contains("duplikaat")) Then Throw New Exception("Täpne duplikaat tuleb eemaldada hoiatusega")
    End Sub

    Private Sub NearDuplicateArcsAndCircles(temp As String)
        Dim input = Path.Combine(temp, "near-arcs.dxf")
        ' ring-ava: suurem (10,004) ja väiksem (10) ring, väiksem ava jääb
        For Each largerFirst In {True, False}
            Dim holes = If(largerFirst, CircleXY(25, 30, 10.004) & CircleXY(25, 30, 10), CircleXY(25, 30, 10) & CircleXY(25, 30, 10.004))
            File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), holes, LabelXY(70, 45, "Hole")))
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 5 Then Throw New Exception("Ring-ava duplikaat tuleb eemaldada (5 objekti), aga on " & d.Parts(0).EntityCount)
            Dim circle = Exported(d, temp, "out-near-circle-" & largerFirst.ToString()).Entities.Circles.Single()
            If Not Near4(circle.Radius, 10) Then Throw New Exception("Ava duplikaadist peab jääma väiksem ring (r=10), aga on r=" & circle.Radius.ToString(CultureInfo.InvariantCulture))
        Next
        ' ketas (väliskontuur on ring): suurem ring jääb
        For Each smallFirst In {True, False}
            File.WriteAllText(input, Doc(If(smallFirst, CircleXY(0, 0, 30) & CircleXY(0, 0, 30.004), CircleXY(0, 0, 30.004) & CircleXY(0, 0, 30)), LabelXY(0, 0, "Disc")))
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 1 Then Throw New Exception("Ketta duplikaat: 1 objekt, aga on " & d.Parts(0).EntityCount & "/" & d.Parts(0).Status)
            Dim circle = Exported(d, temp, "out-disc-" & smallFirst.ToString()).Entities.Circles.Single()
            If Not Near4(circle.Radius, 30.004) Then Throw New Exception("Väliskontuuri ringist peab jääma suurem ring (r=30,004), aga on r=" & circle.Radius.ToString(CultureInfo.InvariantCulture))
        Next
        ' ümardatud nurkadega väliskontuur (sirged + kaared): kaared r=5 ja r=5,004; välimine (5,004) jääb
        Dim rounded = Function(r As Double) As String
                          Return LineXY(5, 0, 95, 0) & LineXY(100, 5, 100, 55) & LineXY(95, 60, 5, 60) & LineXY(0, 55, 0, 5) &
                              ArcXY(95, 5, r, 270, 360) & ArcXY(95, 55, r, 0, 90) & ArcXY(5, 55, r, 90, 180) & ArcXY(5, 5, r, 180, 270)
                      End Function
        For Each largerFirst In {True, False}
            File.WriteAllText(input, Doc(If(largerFirst, rounded(5.004) & rounded(5), rounded(5) & rounded(5.004)), LabelXY(50, 30, "Rounded")))
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 8 Then Throw New Exception("Ümardatud väliskontuur: 8 objekti, aga on " & d.Parts(0).EntityCount & "/" & d.Parts(0).Status)
            ' väliskontuuri kaarel on välimine kaar suurem raadius; kaar 5,004 on keskpunktist väljapoole
            Dim arcs = Exported(d, temp, "out-rounded-" & largerFirst.ToString()).Entities.Arcs.ToList()
            If arcs.Count <> 4 OrElse arcs.Any(Function(a) Not Near4(a.Radius, 5.004)) Then Throw New Exception("Väliskontuuri kaare duplikaadist peab jääma suurema raadiusega kaar, aga on " & String.Join(",", arcs.Select(Function(a) a.Radius.ToString(CultureInfo.InvariantCulture))))
        Next
        ' piluava (sirged + kaared) detaili sees: väiksem ava jääb (kaared r=10 ja r=10,004)
        Dim slot = Function(r As Double) As String
                       Return LineXY(30, 20, 90, 20) & LineXY(90, 40, 30, 40) & ArcXY(90, 30, r, 270, 90) & ArcXY(30, 30, r, 90, 270)
                   End Function
        For Each largerFirst In {True, False}
            File.WriteAllText(input, Doc(RectXY(0, 0, 120, 60), If(largerFirst, slot(10.004) & slot(10), slot(10) & slot(10.004)), LabelXY(10, 10, "Slot")))
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 8 Then Throw New Exception("Piluava: 4 + 4 lõiku/kaart, aga on " & d.Parts(0).EntityCount & "/" & d.Parts(0).Status)
            Dim arcs = Exported(d, temp, "out-slot-" & largerFirst.ToString()).Entities.Arcs.ToList()
            If arcs.Count <> 2 OrElse arcs.Any(Function(a) Not Near4(a.Radius, 10)) Then Throw New Exception("Augu kaare duplikaadist peab jääma väiksem ava (r=10), aga on " & String.Join(",", arcs.Select(Function(a) a.Radius.ToString(CultureInfo.InvariantCulture))))
        Next
    End Sub

    Private Sub NearDuplicatePosition(temp As String)
        ' tabelirežiim: kahekordne väliskontuur (suletud polüjoon, välimine jääb) ja kahekordne nelinurkne ava (väiksem ava jääb)
        For Each bigFirst In {True, False}
            Dim outerPoly = Pairs("0", "LWPOLYLINE", "8", "CUT", "70", "1", "10", "19.996", "20", "19.996", "10", "50.004", "20", "19.996", "10", "50.004", "20", "50.004", "10", "19.996", "20", "50.004")
            Dim innerPoly = Pairs("0", "LWPOLYLINE", "8", "CUT", "70", "1", "10", "20", "20", "20", "10", "50", "20", "20", "10", "50", "20", "50", "10", "20", "20", "50")
            Dim bigHole = PositionLine("CUT", 25.996, 39.996, 35.004, 39.996) & PositionLine("CUT", 35.004, 39.996, 35.004, 45.004) & PositionLine("CUT", 35.004, 45.004, 25.996, 45.004) & PositionLine("CUT", 25.996, 45.004, 25.996, 39.996)
            Dim smallHole = PositionLine("CUT", 26, 40, 35, 40) & PositionLine("CUT", 35, 40, 35, 45) & PositionLine("CUT", 35, 45, 26, 45) & PositionLine("CUT", 26, 45, 26, 40)
            Dim extra = outerPoly & If(bigFirst, bigHole & smallHole, smallHole & bigHole)
            ' fikstuuri oma polüjoon (20..50) on sisemine ja ühtlasi duplikaat
            Dim d = Load(temp, PositionFixture("Pos 2 - 4 pcs", "S=10", extra))
            If d.Parts(0).Status <> "Valmis" Then Throw New Exception("Tabelirežiimi duplikaatidega positsioon: " & d.Parts(0).Status)
            Dim doc = Exported(d, temp, "out-near-pos-" & bigFirst.ToString())
            Dim poly = doc.Entities.Polylines2D.Where(Function(l) l.Vertexes.Count = 4).ToList()
            If poly.Count <> 1 OrElse Not poly.Single().Vertexes.Any(Function(v) Near4(v.Position.X, 19.996)) Then Throw New Exception("Tabelirežiimis väliskontuuri duplikaadist peab jääma välimine polüjoon")
            Dim holeLines = doc.Entities.Lines.ToList()
            If holeLines.Count <> 4 OrElse holeLines.Any(Function(l) Near4(l.StartPoint.X, 35.004) OrElse Near4(l.StartPoint.Y, 39.996) OrElse Near4(l.StartPoint.Y, 45.004)) Then Throw New Exception("Tabelirežiimis ava duplikaadist peab jääma väiksem ava")
        Next
    End Sub

    ' ---- silt augus ----

    ' Mitte kunagi vaikselt vale: detail on kas veaolekus või täpselt ootuspärane (objektide arv).
    Private Sub MustBeErrorOrCount(d As DxfSorter.Drawing, name As String, count As Integer, message As String)
        Dim p = d.Parts.Single(Function(x) x.Name = name)
        If p.Status = "Valmis" AndAlso p.EntityCount <> count Then Throw New Exception(message & ": " & name & " on Valmis " & p.EntityCount & " objektiga (peab olema " & count & " või veaolek)")
    End Sub

    Private Sub MustBeError(d As DxfSorter.Drawing, name As String, message As String)
        If d.Parts.Single(Function(x) x.Name = name).Status = "Valmis" Then Throw New Exception(message & ": " & name & " ei tohi olla Valmis")
    End Sub

    Private Sub HoleLabelPlateAndDisc(temp As String)
        Dim input = Path.Combine(temp, "hole-other.dxf")
        ' plaat kahe august, silt august 1; august 2 teine detail (ketas) oma sildiga: plaat ei tohi saada ainult auguks
        File.WriteAllText(input, Doc(RectXY(0, 0, 300, 200), CircleXY(60, 100, 20), CircleXY(200, 100, 40), LabelXY(60, 100, "Plate"), CircleXY(200, 100, 15), LabelXY(200, 100, "Disc")))
        Dim d As New DxfSorter.Drawing(input)
        MustBeError(d, "Plate", "Plaat, mille augus on silt ja teises augus teine detail")
        MustBeErrorOrCount(d, "Disc", 1, "Ketas teise detaili augus")
    End Sub

    Private Sub HoleLabelLShape(temp As String)
        Dim input = Path.Combine(temp, "hole-l.dxf")
        ' L-kujuline detail, silt augus, lovis väike detail oma augus sildiga
        Dim lShape = {(0.0, 0.0), (100.0, 0.0), (100.0, 40.0), (40.0, 40.0), (40.0, 100.0), (0.0, 100.0)}
        Dim lines = String.Concat(Enumerable.Range(0, 6).Select(Function(i) LineXY(lShape(i).Item1, lShape(i).Item2, lShape((i + 1) Mod 6).Item1, lShape((i + 1) Mod 6).Item2)))
        File.WriteAllText(input, Doc(lines, CircleXY(15, 15, 8), LabelXY(15, 15, "Lholed"), RectXY(60, 60, 80, 80), CircleXY(70, 70, 4), LabelXY(70, 70, "Small")))
        Dim d As New DxfSorter.Drawing(input)
        MustBeError(d, "Lholed", "L-detail, silt augus, lovis teine detail")
        If d.Parts.Single(Function(p) p.Name = "Small").Status <> "Valmis" OrElse d.Parts.Single(Function(p) p.Name = "Small").EntityCount <> 5 Then Throw New Exception("Lovis olev detail (silt tema augus) peab saama väliskontuuri ja augu (5 objekti)")
    End Sub

    Private Sub HoleLabelRingInHole(temp As String)
        Dim input = Path.Combine(temp, "hole-ring.dxf")
        ' ring teise detaili augus, ringi enda augus silt: ring = ketas + auk
        File.WriteAllText(input, Doc(RectXY(0, 0, 300, 300), CircleXY(150, 150, 100), LabelXY(20, 20, "Plate"), CircleXY(150, 150, 60), CircleXY(150, 150, 20), LabelXY(150, 150, "Ring")))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Single(Function(p) p.Name = "Ring").Status <> "Valmis" OrElse d.Parts.Single(Function(p) p.Name = "Ring").EntityCount <> 2 Then Throw New Exception("Ring teise detaili augus: ketas r60 ja auk r20 (2 objekti)")
        MustBeError(d, "Plate", "Plaat, mille augus on teine detail")
    End Sub

    Private Sub HoleLabelCornerAndTwins(temp As String)
        Dim input = Path.Combine(temp, "hole-corner.dxf")
        ' silt materjalis, kuid augu kasti nurgas: detail on väliskontuur, hoiatust "silt augus" ei tohi olla
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LabelXY(58, 38, "Corner")))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 5 OrElse d.Warnings.Any(Function(w) w.Contains("silt asub augus")) Then Throw New Exception("Silt materjalis (augu kasti nurgas) ei ole silt augus: 5 objekti ilma hoiatuseta")
        ' kaks silti samas augus
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(50, 30, 20), LabelXY(45, 30, "TwinA"), LabelXY(55, 30, "TwinB")))
        d = New DxfSorter.Drawing(input)
        If d.Parts.Any(Function(p) p.Status = "Valmis") Then Throw New Exception("Kaks silti samas augus: mõlemad veaolekus")
    End Sub

    Private Sub HoleLabelSlotAndConcentric(temp As String)
        Dim input = Path.Combine(temp, "hole-shapes.dxf")
        ' pilu (2 joont + 2 kaart) sildiga
        File.WriteAllText(input, Doc(RectXY(0, 0, 120, 60), LineXY(30, 20, 90, 20), LineXY(90, 40, 30, 40), ArcXY(90, 30, 10, -90, 90), ArcXY(30, 30, 10, 90, 270), LabelXY(60, 30, "Slot")))
        Dim d As New DxfSorter.Drawing(input)
        MustBeError(d, "Slot", "Silt piluaugus")
        ' kolm kontsentrilist ringi, silt keskel
        File.WriteAllText(input, Doc(CircleXY(0, 0, 40), CircleXY(0, 0, 15), CircleXY(0, 0, 5), LabelXY(0, 0, "Conc")))
        d = New DxfSorter.Drawing(input)
        MustBeErrorOrCount(d, "Conc", 3, "Kontsentrilised ringid")
        If d.Parts(0).Status = "Valmis" AndAlso d.Parts(0).EntityCount = 1 Then Throw New Exception("Kontsentrilised ringid: detailiks ei tohi saada ainult sisemine ring")
    End Sub

    Private Sub HoleLabelCenterMark(temp As String)
        Dim input = Path.Combine(temp, "hole-cross.dxf")
        ' tsentrimärk augus: väliskontuur + auk + rist
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LineXY(45, 30, 55, 30), LineXY(50, 25, 50, 35), LabelXY(50, 30, "Cross")))
        Dim d As New DxfSorter.Drawing(input)
        MustBeErrorOrCount(d, "Cross", 7, "Tsentrimärk augus")
    End Sub

    Private Sub HoleLabelOpenAndTwice(temp As String)
        Dim input = Path.Combine(temp, "hole-open.dxf")
        ' lahtine välimine kontuur, silt augus
        File.WriteAllText(input, Doc(LineXY(0, 0, 100, 0), LineXY(100, 0, 100, 60), LineXY(100, 60, 0, 60), LineXY(0, 60, 0, 0.5), CircleXY(50, 30, 10), LabelXY(50, 30, "OpenOuter")))
        Dim d As New DxfSorter.Drawing(input)
        MustBeErrorOrCount(d, "OpenOuter", 5, "Lahtine välimine kontuur")
        ' tavaline ümmargune auk: väliskontuur ja auk, hoiatus
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LabelXY(50, 30, "Round")))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 5 OrElse Not d.Warnings.Any(Function(w) w.Contains("silt asub augus")) Then Throw New Exception("Ümmargune auk: väliskontuur ja auk (5 objekti) koos hoiatusega")
        ' sama kontuur kahel kihil (ääris joonistatud kaks korda): ei ole raam
        File.WriteAllText(input, Doc(RectLayer(0, 0, 100, 60, "CUT") & RectLayer(0, 0, 100, 60, "MARK") & CircleXY(25, 30, 8) & LabelXY(70, 45, "Twice")))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount < 9 Then Throw New Exception("Kahel kihil joonistatud sama kontuur: detail valmis kõigi objektidega: " & d.Parts(0).Status & "/" & d.Parts(0).EntityCount)
    End Sub

    Private Sub HoleLabelSheet(temp As String)
        Dim input = Path.Combine(temp, "hole-sheet.dxf")
        ' raam kolme sileda ristküliku ümber, sildid materjalis: kõik valmis (leht)
        File.WriteAllText(input, Doc(RectXY(-50, -50, 450, 110), RectXY(0, 0, 100, 60), LabelXY(50, 30, "R1"), RectXY(150, 0, 250, 60), LabelXY(200, 30, "R2"), RectXY(300, 0, 400, 60), LabelXY(350, 30, "R3")))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Any(Function(p) p.Status <> "Valmis" OrElse p.EntityCount <> 4) Then Throw New Exception("Leht mitme sileda detailiga: iga detail 4 objekti, valmis")
        ' sama leht, ühe detaili augus silt: detail on selle detaili väliskontuur koos august
        File.WriteAllText(input, Doc(RectXY(-50, -50, 450, 110), RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LabelXY(50, 30, "InHole"), RectXY(150, 0, 250, 60), LabelXY(200, 30, "R2"), RectXY(300, 0, 400, 60), LabelXY(350, 30, "R3")))
        d = New DxfSorter.Drawing(input)
        If d.Parts.Single(Function(p) p.Name = "InHole").Status <> "Valmis" OrElse d.Parts.Single(Function(p) p.Name = "InHole").EntityCount <> 5 Then Throw New Exception("Silt ümmarguses augus lehel olevas detailis peab andma detaili (5 objekti)")
    End Sub

    Private Sub HoleLabelFrames(temp As String)
        Dim input = Path.Combine(temp, "hole-frames.dxf")
        ' sile ristkülik raamis, üks detail: ebaselge (raami detailiks ei loeta)
        File.WriteAllText(input, Doc(RectXY(-60, -60, 160, 100), RectXY(0, 0, 100, 60), LabelXY(50, 30, "RectF")))
        Dim d As New DxfSorter.Drawing(input)
        MustBeError(d, "RectF", "Sile ristkülik raamis")
        ' üks seib raamis, silt augus
        File.WriteAllText(input, Doc(RectXY(-60, -60, 60, 60), CircleXY(0, 0, 30), CircleXY(0, 0, 10), LabelXY(0, 0, "WF")))
        d = New DxfSorter.Drawing(input)
        MustBeError(d, "WF", "Seib raamis, silt augus")
        ' raam ühe augudega detaili ümber, silt materjalis
        File.WriteAllText(input, Doc(RectXY(-60, -60, 160, 100), RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LabelXY(80, 50, "OneFrame")))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 5 Then Throw New Exception("Raam augudega detaili ümber: detail 5 objekti")
    End Sub

    ' ---- JC: segased detailid ja kontuuri valik klõpsuga ----

    Private Function PartOf(d As DxfSorter.Drawing, name As String) As DxfSorter.Part
        Return d.Parts.Single(Function(x) x.Name = name)
    End Function

    Private Sub ChoiceFlags(temp As String)
        Dim input = Path.Combine(temp, "choice-flags.dxf")
        ' raam sileda detaili ümber (ebaselge), hea detail, nimi liiga pikk (ei ole kontuuri küsimus), silt ilma kontuurita
        File.WriteAllText(input, Doc(RectXY(-60, -60, 160, 100), RectXY(0, 0, 100, 60), LabelXY(50, 30, "Framed"), RectXY(300, 0, 400, 60), LabelXY(350, 30, "Good"),
                                     RectXY(500, 0, 600, 60), LabelXY(550, 30, "TooLongName123"), LabelXY(900, 900, "Lost")))
        Dim d As New DxfSorter.Drawing(input)
        If Not PartOf(d, "Framed").NeedsContourChoice OrElse Not PartOf(d, "Lost").NeedsContourChoice Then Throw New Exception("Ebaselge seos ja kontuurita silt peavad vajama kontuuri valikut")
        If PartOf(d, "Good").NeedsContourChoice OrElse PartOf(d, "TooLongName123").NeedsContourChoice Then Throw New Exception("Hea detail ja nimeviga ei vaja kontuuri valikut")
        If d.ChoiceParts.Count <> 2 OrElse Not d.SupportsContourChoice Then Throw New Exception("ChoiceParts peab sisaldama täpselt segaseid detaile")
        If Not Double.IsFinite(PartOf(d, "Framed").LabelX) OrElse Math.Abs(PartOf(d, "Framed").LabelX - 50) > 0.001 OrElse Math.Abs(PartOf(d, "Lost").LabelY - 900) > 0.001 Then Throw New Exception("Sildi asukoht peab olema detailil")
        If PartOf(d, "Good").IsReady = False OrElse PartOf(d, "Framed").IsReady Then Throw New Exception("IsReady")
        ' silt augus, ümmargune ava: valitud ümbritsev väliskontuur märgitakse
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), LabelXY(50, 30, "Round")))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse String.IsNullOrEmpty(d.Parts(0).Note) OrElse d.Parts(0).NeedsContourChoice Then Throw New Exception("Silt ümmarguses augus: Valmis ja märkus eeldusest")
    End Sub

    Private Sub ChooseInsideFrame(temp As String)
        Dim input = Path.Combine(temp, "choose-frame.dxf")
        File.WriteAllText(input, Doc(RectXY(-60, -60, 160, 100), RectXY(0, 0, 100, 60), LabelXY(50, 30, "RectF")))
        Dim d As New DxfSorter.Drawing(input)
        Dim part = d.Parts(0)
        If part.IsReady OrElse Not part.NeedsContourChoice Then Throw New Exception("Raam üksiku detaili ümber peab olema segane")
        ' klõps sisemise ristküliku sees valib sisemise, mitte raami
        Dim preview = d.ContourShapesAt(50, 30)
        If preview.Count <> 4 Then Throw New Exception("Hõljutamisel peab näitama sisemist kontuuri (4 joont), aga on " & preview.Count)
        Dim result = d.ChooseContourAt(part, 50, 30)
        If Not result.Success OrElse part.Status <> "Valmis (käsitsi valitud)" OrElse part.Status <> DxfSorter.Part.ManualStatus OrElse Not part.IsReady OrElse part.NeedsContourChoice OrElse Not part.ContourChosenManually Then Throw New Exception("Käsitsi valik: " & result.Message & " / " & part.Status)
        If part.EntityCount <> 4 Then Throw New Exception("Sisemine kontuur on 4 objekti, aga on " & part.EntityCount)
        If Not d.Warnings.Any(Function(w) w.Contains("RectF") AndAlso w.Contains("käsitsi")) Then Throw New Exception("Käsitsi valiku hoiatus puudub")
        If d.ChoiceParts.Count <> 0 Then Throw New Exception("Valitud detail ei ole enam segane")
        Dim files = d.Export(Path.Combine(temp, "out-choose-frame"), "")
        If files.Count <> 1 OrElse netDxf.DxfDocument.Load(files(0)).Entities.All.Count() <> 4 Then Throw New Exception("Käsitsi valitud detail peab salvestuma (4 objekti)")
        ' kordusvalik samale kontuurile ei kaota midagi
        If Not d.ChooseContourAt(part, 50, 30).Success OrElse part.EntityCount <> 4 Then Throw New Exception("Kordusvalik")
    End Sub

    Private Sub ChoosePlateFromRectHole(temp As String)
        Dim input = Path.Combine(temp, "choose-hole.dxf")
        ' silt nelinurkses augus (ebaselge), operaator klõpsab plaadi materjalile
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), RectXY(30, 20, 70, 40), LabelXY(50, 30, "Plate")))
        Dim d As New DxfSorter.Drawing(input)
        Dim part = d.Parts(0)
        If part.IsReady OrElse Not part.NeedsContourChoice Then Throw New Exception("Silt nelinurkses augus peab olema segane: " & part.Status)
        ' klõps augu sees valiks augu (väikseim kontuur); plaadi materjalil valitakse plaat koos august
        Dim result = d.ChooseContourAt(part, 10, 10)
        If Not result.Success OrElse part.EntityCount <> 8 OrElse part.Status <> DxfSorter.Part.ManualStatus Then Throw New Exception("Plaat koos august (8 objekti): " & result.Message & " / " & part.EntityCount)
        If d.Export(Path.Combine(temp, "out-choose-hole"), "").Count <> 1 Then Throw New Exception("Salvestamine")
    End Sub

    Private Sub ChooseLShape(temp As String)
        Dim input = Path.Combine(temp, "choose-l.dxf")
        Dim lShape = {(0.0, 0.0), (100.0, 0.0), (100.0, 40.0), (40.0, 40.0), (40.0, 100.0), (0.0, 100.0)}
        Dim lines = String.Concat(Enumerable.Range(0, 6).Select(Function(i) LineXY(lShape(i).Item1, lShape(i).Item2, lShape((i + 1) Mod 6).Item1, lShape((i + 1) Mod 6).Item2)))
        File.WriteAllText(input, Doc(lines, CircleXY(15, 15, 8), LabelXY(15, 15, "Lholed"), RectXY(60, 60, 80, 80), CircleXY(70, 70, 4), LabelXY(70, 70, "Small")))
        Dim d As New DxfSorter.Drawing(input)
        Dim l = PartOf(d, "Lholed")
        If l.IsReady OrElse Not l.NeedsContourChoice Then Throw New Exception("L-detail lovis oleva detailiga peab automaatselt jääma tagasi lükatuks: " & l.Status)
        Dim small = PartOf(d, "Small")
        If Not small.IsReady Then Throw New Exception("Lovis olev detail jääb valmis")
        ' klõps L-i materjalil (püstvarras) valib L koos august, mitte lovis olevat väikest detaili
        Dim result = d.ChooseContourAt(l, 20, 70)
        If Not result.Success OrElse l.EntityCount <> 7 OrElse l.Status <> DxfSorter.Part.ManualStatus Then Throw New Exception("L koos august (7 objekti): " & result.Message & " / " & l.EntityCount)
        If small.EntityCount <> 5 OrElse small.Status <> "Valmis" Then Throw New Exception("Lovis olev detail ei tohi muutuda")
        Dim files = d.Export(Path.Combine(temp, "out-choose-l"), "")
        If files.Count <> 2 OrElse files.Select(Function(f) netDxf.DxfDocument.Load(f).Entities.All.Count()).OrderBy(Function(c) c).SequenceEqual({5, 7}) = False Then Throw New Exception("Mõlemad detailid salvestuvad (5 ja 7 objekti)")
    End Sub

    Private Sub ChooseRefusals(temp As String)
        Dim input = Path.Combine(temp, "choose-refuse.dxf")
        ' raam, selle sees detail "Framed" ning raami materjalis kaks teist silti: kõik kolm on ebaselged
        File.WriteAllText(input, Doc(RectXY(-60, -60, 160, 100), RectXY(0, 0, 100, 60), LabelXY(50, 30, "Framed"), LabelXY(-40, -40, "Lost"), LabelXY(140, 80, "Third")))
        Dim d As New DxfSorter.Drawing(input)
        Dim framed = PartOf(d, "Framed"), lost = PartOf(d, "Lost"), third = PartOf(d, "Third")
        If d.Parts.Any(Function(p) p.IsReady) Then Throw New Exception("Raam teiste siltidega: kõik ebaselged")
        Dim before = lost.Status
        Dim outside = d.ChooseContourAt(lost, 1000, 1000)
        If outside.Success OrElse String.IsNullOrEmpty(outside.Message) OrElse lost.Status <> before OrElse lost.IsReady Then Throw New Exception("Punktis, kus kontuuri pole, peab tulema teade ja detail jääb muutmata")
        ' raami materjalile klõpsates on raami materjalis teise detaili silt
        Dim frame = d.ChooseContourAt(lost, -40, -40)
        If frame.Success OrElse Not frame.Message.Contains("Third") AndAlso Not frame.Message.Contains("Framed") Then Throw New Exception("Raami materjali ei tohi valida, kui seal on teise detaili silt: " & frame.Message)
        If Not d.ChooseContourAt(framed, 50, 30).Success Then Throw New Exception("Framed sisemine kontuur")
        ' Third klõpsab Framed kontuuri sisse: kattub detailiga Framed
        Dim overlap = d.ChooseContourAt(third, 50, 30)
        If overlap.Success OrElse Not overlap.Message.Contains("Framed") OrElse third.IsReady Then Throw New Exception("Valitud kontuur kattub Framed-iga: " & overlap.Message)
        ' hea nimeta detail (nimeviga) ei ole kontuurivalikuga parandatav
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), LabelXY(50, 30, "WayTooLongNameHere")))
        Dim bad As New DxfSorter.Drawing(input)
        Dim attempt = bad.ChooseContourAt(bad.Parts(0), 50, 30)
        If attempt.Success OrElse bad.Parts(0).IsReady Then Throw New Exception("Nimeviga ei tohi kontuuri valikuga kaduda")
    End Sub

    Private Sub ShapesForDisplay(temp As String)
        Dim input = Path.Combine(temp, "shapes.dxf")
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), CircleXY(50, 30, 10), ArcXY(20, 20, 5, 0, 90),
            Pairs("0", "LWPOLYLINE", "8", "0", "70", "1", "10", "200", "20", "0", "10", "250", "20", "0", "10", "250", "20", "50"),
            LabelXY(80, 50, "Shp")))
        Dim d As New DxfSorter.Drawing(input)
        Dim shapes = d.Shapes()
        If shapes.Count <> 7 OrElse shapes.Where(Function(s) s.Kind = DxfSorter.ShapeKind.Line).Count() <> 4 OrElse shapes.Where(Function(s) s.Kind = DxfSorter.ShapeKind.Circle).Count() <> 1 OrElse shapes.Where(Function(s) s.Kind = DxfSorter.ShapeKind.Arc).Count() <> 1 OrElse shapes.Where(Function(s) s.Kind = DxfSorter.ShapeKind.Polyline).Count() <> 1 Then Throw New Exception("Kuju loend: " & shapes.Count)
        Dim circle = shapes.Single(Function(s) s.Kind = DxfSorter.ShapeKind.Circle)
        If Math.Abs(circle.CenterX - 50) > 0.001 OrElse Math.Abs(circle.Radius - 10) > 0.001 Then Throw New Exception("Ringi andmed")
        Dim poly = shapes.Single(Function(s) s.Kind = DxfSorter.ShapeKind.Polyline)
        If poly.Vertices.Count <> 3 OrElse Math.Abs(poly.Vertices(1).X - 250) > 0.0001 OrElse Not poly.Closed Then Throw New Exception("Polüjoone andmed")
        Dim extent = d.Extent
        If Math.Abs(extent.MinX) > 0.001 OrElse Math.Abs(extent.MaxX - 250) > 0.001 OrElse Math.Abs(extent.MaxY - 60) > 0.001 Then Throw New Exception("Piirkast")
        If d.PartShapes(d.Parts(0)).Count <> 0 AndAlso d.Parts(0).Status = "Valmis" AndAlso d.PartShapes(d.Parts(0)).Count <> d.Parts(0).EntityCount Then Throw New Exception("Detaili kujud")
    End Sub


    ' ---- g4: kontrollija leidude parandused ja kontuuri valiku reeglid ----

    Private Sub NearDuplicateWithOpenLines(temp As String)
        Dim input = Path.Combine(temp, "near-open.dxf")
        Dim center = Pairs("0", "LINE", "8", "CENTER", "10", "50", "20", "5", "11", "50", "21", "55") & Pairs("0", "LINE", "8", "CENTER", "10", "5", "20", "30", "11", "95", "21", "30")
        Dim outer = LineXY(0, -0.006, 100, -0.006) & LineXY(100.006, 0, 100.006, 60) & LineXY(100, 60.006, 0, 60.006) & LineXY(-0.006, 60, -0.006, 0)
        ' lahtised jooned (keskjooned) ei tohi materjali poolt ümber pöörata: väliskontuuril jääb alati välimine
        For Each outerFirst In {True, False}
            Dim rect = RectXY(0, 0, 100, 60)
            File.WriteAllText(input, Doc(If(outerFirst, outer & rect, rect & outer), center, LabelXY(80, 45, "OpenLines")))
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 6 Then Throw New Exception("Kahekordne väliskontuur + 2 keskjoont: 6 objekti, aga on " & d.Parts(0).EntityCount & " / " & d.Parts(0).Status)
            Dim lines = Exported(d, temp, "out-open-" & outerFirst.ToString()).Entities.Lines.Where(Function(l) l.Layer.Name <> "CENTER").ToList()
            Dim bottom = lines.Any(Function(l) Near4(l.StartPoint.Y, -0.006) AndAlso Near4(l.EndPoint.Y, -0.006))
            Dim right = lines.Any(Function(l) Near4(l.StartPoint.X, 100.006) AndAlso Near4(l.EndPoint.X, 100.006))
            Dim top = lines.Any(Function(l) Near4(l.StartPoint.Y, 60.006) AndAlso Near4(l.EndPoint.Y, 60.006))
            Dim left = lines.Any(Function(l) Near4(l.StartPoint.X, -0.006) AndAlso Near4(l.EndPoint.X, -0.006))
            If Not (bottom AndAlso right AndAlso top AndAlso left) Then Throw New Exception("Keskjoonte korral peab väliskontuuril jääma välimine joon (välimine enne = " & outerFirst.ToString() & ")")
        Next
        ' väliskontuuri küljed on avatud kahe tipuga polüjooned, osa alumisest servast on kaetud lühema lõiguga: ka siis jääb välimine
        Dim sides = Pairs("0", "LWPOLYLINE", "8", "0", "70", "0", "10", "100.006", "20", "0", "10", "100.006", "20", "60") & Pairs("0", "LWPOLYLINE", "8", "0", "70", "0", "10", "-0.006", "20", "60", "10", "-0.006", "20", "0")
        Dim inner = LineXY(0, 0, 100, 0) & LineXY(0, 60, 100, 60) & Pairs("0", "LWPOLYLINE", "8", "0", "70", "0", "10", "100", "20", "0", "10", "100", "20", "60") & Pairs("0", "LWPOLYLINE", "8", "0", "70", "0", "10", "0", "20", "60", "10", "0", "20", "0")
        Dim frameOuter = LineXY(0, -0.006, 100, -0.006) & LineXY(100, 60.006, 0, 60.006) & LineXY(30, -0.006, 70, -0.006) & sides
        For Each outerFirst In {True, False}
            File.WriteAllText(input, Doc(If(outerFirst, frameOuter & inner, inner & frameOuter), center, LabelXY(80, 45, "PolySides")))
            Dim d As New DxfSorter.Drawing(input)
            Dim kept = Exported(d, temp, "out-open-sides-" & outerFirst.ToString())
            Dim hasLeft = kept.Entities.Polylines2D.Any(Function(l) l.Vertexes.All(Function(v) Near4(v.Position.X, -0.006)))
            Dim hasRight = kept.Entities.Polylines2D.Any(Function(l) l.Vertexes.All(Function(v) Near4(v.Position.X, 100.006)))
            Dim hasBottom = kept.Entities.Lines.Any(Function(l) l.Layer.Name <> "CENTER" AndAlso Near4(l.StartPoint.Y, -0.006) AndAlso Near4(l.EndPoint.Y, -0.006) AndAlso Math.Abs(l.EndPoint.X - l.StartPoint.X) > 90)
            Dim hasTop = kept.Entities.Lines.Any(Function(l) Near4(l.StartPoint.Y, 60.006) AndAlso Near4(l.EndPoint.Y, 60.006))
            If Not (hasLeft AndAlso hasRight AndAlso hasBottom AndAlso hasTop) Then Throw New Exception("Polüjoonest küljed ja keskjooned: peab jääma välimine kontuur (välimine enne = " & outerFirst.ToString() & ")")
        Next
        ' kahekordne ava keskjoonega augus: jääb sisemine (väiksem) ava
        Dim big = RectXY(19.994, 39.994, 35.006, 45.006), small = RectXY(20, 40, 35, 45)
        For Each bigFirst In {True, False}
            File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), If(bigFirst, big & small, small & big), Pairs("0", "LINE", "8", "CENTER", "10", "27", "20", "38", "11", "27", "21", "47"), LabelXY(70, 20, "OpenHole")))
            Dim d As New DxfSorter.Drawing(input)
            Dim holeLines = Exported(d, temp, "out-open-hole-" & bigFirst.ToString()).Entities.Lines.Where(Function(l) l.Layer.Name <> "CENTER" AndAlso l.StartPoint.X > 10 AndAlso l.StartPoint.X < 40 AndAlso l.StartPoint.Y > 30 AndAlso l.StartPoint.Y < 50 AndAlso l.EndPoint.X < 40 AndAlso l.EndPoint.Y > 30 AndAlso l.EndPoint.Y < 50).ToList()
            If holeLines.Count <> 4 OrElse holeLines.Any(Function(l) Near4(l.StartPoint.X, 19.994) OrElse Near4(l.EndPoint.X, 35.006) OrElse Near4(l.StartPoint.Y, 39.994) OrElse Near4(l.EndPoint.Y, 45.006)) Then Throw New Exception("Keskjoonega ava: peab jääma sisemine ava (suurem enne = " & bigFirst.ToString() & ")")
        Next
    End Sub

    Private Sub NearDuplicateMeters(temp As String)
        Dim input = Path.Combine(temp, "near-meters.dxf")
        ' joonis meetrites ($INSUNITS=6): tolerants 0,00001 m, väliskontuur 6 µm nihkega, ring-ava 6 µm suurema raadiusega
        Dim outer = LineXY(0, -0.000006, 0.1, -0.000006) & LineXY(0.100006, 0, 0.100006, 0.06) & LineXY(0.1, 0.060006, 0, 0.060006) & LineXY(-0.000006, 0.06, -0.000006, 0)
        For Each outerFirst In {True, False}
            Dim rect = RectXY(0, 0, 0.1, 0.06), holes = CircleXY(0.03, 0.03, 0.01) & CircleXY(0.03, 0.03, 0.010006) & CircleXY(0.07, 0.03, 0.010006) & CircleXY(0.07, 0.03, 0.01) & CircleXY(0.05, 0.045, 0.01) & CircleXY(0.05, 0.045, 0.010006)
            Dim text = Pairs("0", "SECTION", "2", "HEADER", "9", "$INSUNITS", "70", "6", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") & If(outerFirst, outer & rect, rect & outer) & holes & LabelXY(0.08, 0.05, "Meters") & Pairs("0", "ENDSEC", "0", "EOF")
            File.WriteAllText(input, text)
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 7 Then Throw New Exception("Meetrites joonis: 4 lõiku + 3 ringi, aga on " & d.Parts(0).EntityCount & " / " & d.Parts(0).Status)
            Dim reopened = Exported(d, temp, "out-meters-" & outerFirst.ToString())
            If reopened.Entities.Circles.Count() <> 3 OrElse reopened.Entities.Circles.Any(Function(c) Math.Abs(c.Radius - 0.01) > 0.0000001) Then Throw New Exception("Meetrites joonisel peab jääma väiksem ava (r=0,01) igal kolmel augul")
            If Not reopened.Entities.Lines.Any(Function(l) Math.Abs(l.StartPoint.Y + 0.000006) < 0.0000001 AndAlso Math.Abs(l.EndPoint.Y + 0.000006) < 0.0000001) OrElse Not reopened.Entities.Lines.Any(Function(l) Math.Abs(l.StartPoint.X - 0.100006) < 0.0000001 AndAlso Math.Abs(l.EndPoint.X - 0.100006) < 0.0000001) Then Throw New Exception("Meetrites joonisel peab väliskontuuril jääma välimine joon (välimine enne = " & outerFirst.ToString() & ")")
        Next
    End Sub

    ' GitHubi mitmekeelne lugeja (docs/multilingual-labels.md) loeb ka "THICKNESS 5" ja "THICKNESS:5": paksus on 5, mitte vaikselt kaust "Paksuseta".
    ' Märksõna ilma loetava väärtuseta ("THICKNESS viis") on vigane paksus.
    Private Sub ThicknessWithoutEquals(temp As String)
        Dim input = Path.Combine(temp, "thickness-noequals.dxf")
        For Each content In {"QUANTITY=1\PPART_NAME=T1\PTHICKNESS 5", "QUANTITY=1\PPART_NAME=T1\PTHICKNESS:5"}
            File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "T1", content)))
            Dim d As New DxfSorter.Drawing(input)
            If d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).Thickness <> "5" Then Throw New Exception("THICKNESS 5 ja THICKNESS:5 annavad paksuse 5: " & d.Parts(0).Status & "/" & d.Parts(0).Thickness)
        Next
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), Label(50, 30, "T1", "QUANTITY=1\PPART_NAME=T1\PTHICKNESS viis")))
        Dim bad As New DxfSorter.Drawing(input)
        If bad.Parts(0).Status = "Valmis" OrElse Not bad.Parts(0).Status.StartsWith("Paksus on vigane") Then Throw New Exception("Loetamatu paksus peab andma veaoleku, ei tohi minna vaikselt kausta Paksuseta: " & bad.Parts(0).Status)
    End Sub

    Private Sub ChooseNameRules(temp As String)
        Dim input = Path.Combine(temp, "choose-names.dxf")
        Dim frame = RectXY(-60, -60, 160, 100) & RectXY(0, 0, 100, 60)
        ' keelatud märk asendatakse nagu automaatsel tuvastusel
        File.WriteAllText(input, Doc(frame, Label(50, 30, "AB/CD", "QUANTITY=2\PPART_NAME=AB/CD\PTHICKNESS=5")))
        Dim d As New DxfSorter.Drawing(input)
        Dim part = d.Parts(0)
        If Not part.NeedsContourChoice Then Throw New Exception("Raamiga detail peab olema segane")
        If Not d.ChooseContourAt(part, 50, 30).Success OrElse part.Name <> "AB-CD" OrElse part.OriginalName <> "AB/CD" OrElse Not d.Warnings.Any(Function(w) w.StartsWith("Nimi muudetud:") AndAlso w.Contains("AB-CD")) Then Throw New Exception("Käsitsi valitud detaili nimi 'AB/CD' peab muutuma 'AB-CD' hoiatusega: " & part.Name)
        Dim files = d.Export(Path.Combine(temp, "out-choose-names"), "")
        If files.Count <> 1 OrElse Path.GetFileName(files(0)) <> "AB-CD_2TK.dxf" OrElse Path.GetFileName(Path.GetDirectoryName(files(0))) <> "5mm" Then Throw New Exception("Käsitsi valitud detail peab salvestuma failina AB-CD_2TK.dxf kausta 5mm")
        ' liiga pikk, reserveeritud ja punktiga lõppev nimi: valik keeldub, detail jääb segaseks ja muutmata
        For Each bad In {"THIS_IS_A_VERY_LONG_NAME", "CON", "AB."}
            File.WriteAllText(input, Doc(frame, Label(50, 30, bad, "QUANTITY=1\PPART_NAME=" & bad & "\PTHICKNESS=5")))
            Dim e As New DxfSorter.Drawing(input)
            Dim attempt = e.ChooseContourAt(e.Parts(0), 50, 30)
            If attempt.Success OrElse Not attempt.Message.StartsWith("Nimi ei sobi") OrElse e.Parts(0).IsReady OrElse Not e.Parts(0).NeedsContourChoice OrElse e.Parts(0).Name <> bad Then Throw New Exception("Nimi '" & bad & "' peab käsitsi valikul keelduma: " & attempt.Message)
        Next
        ' paksuseta käsitsi valitud detail: hoiatus ja kaust Paksuseta
        File.WriteAllText(input, Doc(frame, Label(50, 30, "NoT", "QUANTITY=1\PPART_NAME=NoT")))
        Dim n As New DxfSorter.Drawing(input)
        If Not n.ChooseContourAt(n.Parts(0), 50, 30).Success OrElse Not n.Warnings.Any(Function(w) w.StartsWith("Paksus puudub detailil NoT")) Then Throw New Exception("Paksuseta käsitsi valitud detail peab andma hoiatuse")
        Dim noThickness = n.Export(Path.Combine(temp, "out-choose-nothickness"), "")
        If noThickness.Count <> 1 OrElse Path.GetFileName(Path.GetDirectoryName(noThickness(0))) <> "Paksuseta" Then Throw New Exception("Paksuseta käsitsi valitud detail peab minema kausta Paksuseta")
    End Sub

    ' Keermeauk: kaks kontsentrilist ringi augus, mõlemal pole silti. Käsitsi valik peab andma sama detaili mis automaatne tuvastus
    ' (mõlemad ringid); teise detaili silt augus teeb selle saare võõraks (sinna ei tohi jääda).
    Private Sub ChooseKeepsUnlabelledIslands(temp As String)
        Dim input = Path.Combine(temp, "choose-thread.dxf")
        File.WriteAllText(input, Doc(RectXY(-60, -60, 160, 100), RectXY(0, 0, 100, 60), CircleXY(30, 30, 10), CircleXY(30, 30, 6), LabelXY(80, 30, "Thr")))
        Dim d As New DxfSorter.Drawing(input)
        Dim part = PartOf(d, "Thr")
        If part.EntityCount <> 6 Then Throw New Exception("Automaatne tuvastus peab andma ristküliku ja kaks ringi (6 objekti): " & part.Status & " / " & part.EntityCount)
        Dim result = d.ChooseContourAt(part, 80, 30)
        If Not result.Success OrElse part.EntityCount <> 6 Then Throw New Exception("Käsitsi valik peab säilitama keermeaugu sildita ringi (6 objekti): " & result.Message & " / " & part.EntityCount)
        Dim nested = Path.Combine(temp, "choose-nested.dxf")
        File.WriteAllText(nested, Doc(RectXY(-60, -60, 160, 100), RectXY(0, 0, 100, 60), CircleXY(30, 30, 10), RectXY(26, 26, 34, 34), LabelXY(80, 30, "Host"), LabelXY(30, 30, "Nest")))
        Dim e As New DxfSorter.Drawing(nested)
        Dim host = PartOf(e, "Host")
        Dim chosen = e.ChooseContourAt(host, 80, 30)
        If Not chosen.Success OrElse host.EntityCount <> 5 Then Throw New Exception("Augus oleva teise detaili saar ei kuulu detailile (rist 4 + auk 1): " & chosen.Message & " / " & host.EntityCount)
    End Sub

    Private Sub ChooseRefusesUnsupportedInBox(temp As String)
        Dim input = Path.Combine(temp, "choose-spline.dxf")
        File.WriteAllText(input, Doc(RectXY(-60, -60, 160, 100), RectXY(0, 0, 100, 60), Pairs("0", "SPLINE", "8", "0", "70", "8", "71", "3", "72", "0", "73", "4", "10", "10", "20", "10", "10", "30", "20", "20", "10", "50", "20", "40", "10", "70", "20", "10"), LabelXY(80, 30, "Spl")))
        Dim d As New DxfSorter.Drawing(input)
        Dim part = PartOf(d, "Spl")
        Dim result = d.ChooseContourAt(part, 50, 50)
        If result.Success OrElse part.Status = DxfSorter.Part.ManualStatus OrElse Not result.Message.Contains("SPLINE") Then Throw New Exception("Toetamata objekt kontuuri kastis peab valiku keelama ja nimetama tüübi: " & result.Message & " / " & part.Status)
    End Sub

    Private Sub ChoiceNameNote(temp As String)
        Dim input = Path.Combine(temp, "choice-name-note.dxf")
        File.WriteAllText(input, Doc(RectXY(-60, -60, 160, 100), RectXY(0, 0, 100, 60), LabelXY(50, 30, "ABCDEFGHIJKLMNO")))
        Dim d As New DxfSorter.Drawing(input)
        Dim part = d.Parts(0)
        If Not part.NeedsContourChoice OrElse part.Note Is Nothing OrElse Not part.Note.Contains("nimi ei sobi") OrElse Not part.Note.Contains("15") Then Throw New Exception("Segase detaili nimeprobleem peab olema märkuses: " & part.Status & " / " & part.Note)
        If d.ChooseContourAt(part, 50, 30).Success Then Throw New Exception("Sobimatu nimega detaili valik peab keelduma")
    End Sub

    Private Sub PaperSpaceLabelIgnored(temp As String)
        Dim input = Path.Combine(temp, "paper-label.dxf")
        Dim paperLabel = Label(500, 500, "Ghost", "QUANTITY=1\PPART_NAME=Ghost\PTHICKNESS=5").Replace(Pairs("0", "MTEXT"), Pairs("0", "MTEXT", "67", "1"))
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), LabelXY(50, 30, "Real"), paperLabel))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts.Count <> 1 OrElse d.Parts(0).Name <> "Real" OrElse d.Parts(0).Status <> "Valmis" Then Throw New Exception("Paberiruumi silt ei tohi anda detaili: " & String.Join(", ", d.Parts.Select(Function(p) p.Name & "=" & p.Status)))
        If Not d.Warnings.Any(Function(w) w.StartsWith("Paberiruumi objektid jäeti vahele", StringComparison.Ordinal) AndAlso w.Contains("MTEXT")) Then Throw New Exception("Paberiruumi silt peab andma vahelejätmise hoiatuse: " & String.Join(" | ", d.Warnings))
    End Sub

    Private Sub ChooseOverlapAndNull(temp As String)
        Dim input = Path.Combine(temp, "choose-twins.dxf")
        ' kaks silti samas augus: mõlemad segased; kui esimene on plaadi valinud, ei saa teine sama kontuuri võtta
        File.WriteAllText(input, Doc(RectXY(0, 0, 100, 60), RectXY(30, 20, 70, 40), LabelXY(45, 30, "TwinA"), LabelXY(55, 30, "TwinB")))
        Dim d As New DxfSorter.Drawing(input)
        Dim a = PartOf(d, "TwinA"), b = PartOf(d, "TwinB")
        If a.IsReady OrElse b.IsReady Then Throw New Exception("Kaks silti samas augus: mõlemad segased")
        Dim first = d.ChooseContourAt(a, 10, 10)
        If Not first.Success Then Throw New Exception("TwinA plaat: " & first.Message)
        Dim second = d.ChooseContourAt(b, 10, 10)
        If second.Success OrElse b.IsReady OrElse Not second.Message.Contains("TwinA") Then Throw New Exception("Teine silt ei tohi sama kontuuri võtta: " & second.Message)
        If d.PartShapes(Nothing).Count <> 0 Then Throw New Exception("PartShapes(Nothing) peab andma tühja loendi")
    End Sub

    ' ---- abifunktsioonid ----

    Private Function Load(temp As String, content As String) As DxfSorter.Drawing
        Dim input = Path.Combine(temp, "load-" & Guid.NewGuid().ToString("N") & ".dxf")
        File.WriteAllText(input, content)
        Return New DxfSorter.Drawing(input)
    End Function

    Private Function N(value As Double) As String
        Return value.ToString(CultureInfo.InvariantCulture)
    End Function
    Private Function Pairs(ParamArray values As String()) As String
        Return String.Join(vbLf, values) & vbLf
    End Function
    Private Function LineXY(x0 As Double, y0 As Double, x1 As Double, y1 As Double) As String
        Return Pairs("0", "LINE", "10", N(x0), "20", N(y0), "11", N(x1), "21", N(y1))
    End Function
    Private Function RectXY(x0 As Double, y0 As Double, x1 As Double, y1 As Double) As String
        Return LineXY(x0, y0, x1, y0) & LineXY(x1, y0, x1, y1) & LineXY(x1, y1, x0, y1) & LineXY(x0, y1, x0, y0)
    End Function
    Private Function RectLayer(x0 As Double, y0 As Double, x1 As Double, y1 As Double, layer As String) As String
        Return RectXY(x0, y0, x1, y1).Replace(Pairs("0", "LINE"), Pairs("0", "LINE", "8", layer))
    End Function
    Private Function CircleXY(x As Double, y As Double, r As Double) As String
        Return Pairs("0", "CIRCLE", "10", N(x), "20", N(y), "40", N(r))
    End Function
    Private Function ArcXY(x As Double, y As Double, r As Double, a0 As Double, a1 As Double) As String
        Return Pairs("0", "ARC", "10", N(x), "20", N(y), "40", N(r), "50", N(a0), "51", N(a1))
    End Function
    Private Function LabelXY(x As Double, y As Double, name As String) As String
        Return Label(x, y, name, "QUANTITY=1\PPART_NAME=" & name & "\PTHICKNESS=5")
    End Function
    Private Function Label(x As Double, y As Double, name As String, text As String) As String
        Return Pairs("0", "MTEXT", "10", N(x), "20", N(y), "1", text)
    End Function
    Private Function Doc(ParamArray entities As String()) As String
        Return Pairs("0", "SECTION", "2", "HEADER", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") & String.Concat(entities) & Pairs("0", "ENDSEC", "0", "EOF")
    End Function
    ' Eraldi paigutatud detailid (üks igaühele) nimedega names, igaüks 5 mm.
    Private Function NamedParts(ParamArray names As String()) As String
        Dim result = ""
        For i = 0 To names.Length - 1
            result &= RectXY(i * 200, 0, i * 200 + 100, 60) & CircleXY(i * 200 + 75, 30, 5) & LabelXY(i * 200 + 20, 20, names(i))
        Next
        Return Doc(result)
    End Function
    Private Function PositionLine(layer As String, x0 As Double, y0 As Double, x1 As Double, y1 As Double) As String
        Return Pairs("0", "LINE", "8", layer, "10", N(x0), "20", N(y0), "11", N(x1), "21", N(y1))
    End Function
    ' Positsioonitabeli joonis (nagu PositionRegression): lahter, lõikekontuur (CUT) ja silt; header = paksuse päis (võib olla tühi).
    Private Function PositionFixture(label As String, header As String, Optional extra As String = "") As String
        Dim result = Pairs("0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1032", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") &
            Pairs("0", "LINE", "8", "TABLE", "10", "-10", "20", "-1000", "11", "-10", "21", "200") &
            Pairs("0", "LINE", "8", "TABLE", "10", "110", "20", "-1000", "11", "110", "21", "200") &
            Pairs("0", "LWPOLYLINE", "8", "FRAME", "70", "1", "10", "0", "20", "0", "10", "100", "20", "0", "10", "100", "20", "80", "10", "0", "20", "80") &
            Pairs("0", "LWPOLYLINE", "8", "CUT", "70", "1", "10", "20", "20", "20", "10", "50", "20", "20", "10", "50", "20", "50", "10", "20", "20", "50") &
            Pairs("0", "CIRCLE", "8", "CUT", "10", "35", "20", "35", "40", "5") &
            Pairs("0", "TEXT", "8", "INFO", "10", "10", "20", "70", "40", "2.5", "1", label)
        If header <> "" Then result &= Pairs("0", "TEXT", "8", "TABLE", "10", "10", "20", "100", "40", "2.5", "1", header)
        Return result & extra & Pairs("0", "ENDSEC", "0", "EOF")
    End Function
End Module
