Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.Bending

' Painde kontroll vs BySofti päris painded (ANALYYS §3 p 2): BySoft 7 Parts\*.box detailide tööriistaga painded (koondatud, anonüümne
' CSV: materjal, pere, t, matriits, tempel, sisenurk, BySofti mahaarvamine, arv; detailide nimesid ei ole). Iga rea kohta arvutab
' programm sama materjali, paksuse, matriitsi, templi ja nurgaga mahaarvamise (BendCalculator.Calculate, kinnitusteta) ja võrdleb.
' Kontroll kukub, kui mõne allika keskmine absoluutviga kasvab üle mõõdetud taseme või kui võrreldavaid painded jääb vähemaks
' (nt tööriistade või materjalide laadimine läks katki).
Friend Module BySoftDeductionRegression

    Friend Class Row
        Public Material As String
        Public Family As String
        Public Thickness As Double
        Public Die As String
        Public Punch As String
        ' BySofti sisenurk (90 = täisnurk, 180 = sirge); programmi paindenurk = 180 − sisenurk.
        Public IncludedAngle As Double
        Public BySoft As Double
        ' Võrdlusväärtus. Teravnurga juures (sisenurk < 90°) salvestab BySoft detaili mahaarvamise välismõõdust puutujani
        ' (DIN 6935), programm aga virtuaalse teravnurgani. Siin teisendatakse BySofti väärtus teravnurgani:
        ' + 2(ri + t)(tan(β/2) − 1), ri = programmi siseraadius. Muul nurgal on see sama mis BySoft.
        Public Reference As Double = Double.NaN
        Public Count As Integer
        ' Programmi tulemus; Source = Nothing, kui materjali või tööriista programmis ei ole.
        Public Program As Double = Double.NaN
        Public Source As String
    End Class

    ' Mõõdetud 01.12.2026 (main fe32461 sisse ehitatud Bystronicu andmed + templid P05SR-155 ja P07SR-155): allikas → (painded,
    ' keskmine |viga| mm painde kohta). Kui tabel või valem paraneb, langeta siin taset; kui kasvab, uuri enne, kas BySoft või programm on õige.
    ' Ümber mõõdetud 02.12.2026 (main 7253d07): 63ca931 märgib sama templi raadiusega, kuid teise matriitsi õlaraadiusega tabeli
    ' (samm 1b) TableNearTool-iks, mitte enam TableExact-iks. 324 painet vahetas ainult allikat, ühegi painde mahaarvamine ei muutunud.
    ' Ümber mõõdetud 04.12.2026 (main 9a8c767): teravnurga painded (74, sisenurk < 90°) võrreldakse nüüd BySofti teravnurgani
    ' teisendatud väärtusega (vt Row.Reference). Varem oli neil näiv viga 4–6 mm. Ühegi painde programmi väärtus ei muutunud.
    ' 12.12.2026: Xpert 320 operaatori read (xpert320.csv): 8 painet (1.4301 t2 V16 + P07R-250) said lähima tööriista 4,13 asemel
    ' pingi rea 4,58 (BySoft 4,395 ja 4,585): viga 0,36 → 0,10 mm painde kohta; TableNearTool 583 → 575 painet.
    ' 15.12.2026: operaatori rida S235JR t10 V80 + P07R-175 = 18,07 (xpert320.csv): 4 painet said valemi 18,59 asemel pingi rea,
    ' mis on sama mis BySofti arhiivis (18,07): Formula 865 → 861 painet, PressTable 8 → 12 painet (viga 0,095 → 0,063 mm).
    ' 18.12.2026: operaatori read S355MC ja DD11 t10 V80 + P12SR-110-R10 = 18,63 (xpert320.csv): 7 DD11 painet said lähima tööriista
    ' 20,11 asemel pingi rea (BySoft 18,628): TableNearTool 575 → 568 painet (viga 0,293 → 0,277), PressTable 12 → 19 painet (0,064 → 0,041).
    Private ReadOnly Baseline As New Dictionary(Of String, (Bends As Integer, Mae As Double)) From {
        {"TableExact", (2016, 0.242)},
        {"TableNearTool", (568, 0.277)},
        {"PressTable", (19, 0.041)},
        {"TableInterpolated", (128, 0.044)},
        {"GeometricModel", (1975, 0.144)},
        {"Formula", (861, 0.260)}}

    Private Const ResourceName As String = "DxfSorter.Checks.bysoft_mahaarvamised.csv"

    Public Function Load() As List(Of Row)
        Dim rows As New List(Of Row)
        Using stream = GetType(BySoftDeductionRegression).Assembly.GetManifestResourceStream(ResourceName)
            If stream Is Nothing Then Throw New Exception("Manustatud " & ResourceName & " puudub.")
            Using reader As New StreamReader(stream, Encoding.UTF8)
                Dim header = reader.ReadLine()
                If header <> "materjal;pere;t;matriits;tempel;sisenurk;bysoft;arv" Then Throw New Exception("BySofti CSV päis on muutunud: " & header)
                Do
                    Dim line = reader.ReadLine()
                    If line Is Nothing Then Exit Do
                    If line.Trim().Length = 0 Then Continue Do
                    Dim f = line.Split(";"c)
                    If f.Length <> 8 Then Throw New Exception("BySofti CSV rida: " & line)
                    rows.Add(New Row With {.Material = f(0), .Family = f(1), .Thickness = Num(f(2)), .Die = f(3), .Punch = f(4),
                        .IncludedAngle = Num(f(5)), .BySoft = Num(f(6)), .Count = Integer.Parse(f(7), CultureInfo.InvariantCulture)})
                Loop
            End Using
        End Using
        Return rows
    End Function

    Private Function Num(text As String) As Double
        Return Double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)
    End Function

    ' Tööriist nime järgi (tühikud otstes ei loe); kui täpset nime ei ole, siis nimi enne " - " (BySofti kataloogikoodi variant).
    Private Function FindByName(Of T)(items As IEnumerable(Of T), name As String, getName As Func(Of T, String)) As T
        Dim wanted = name.Trim()
        Dim hit = items.FirstOrDefault(Function(x) String.Equals(If(getName(x), "").Trim(), wanted, StringComparison.OrdinalIgnoreCase))
        If hit IsNot Nothing Then Return hit
        Dim cut = wanted.IndexOf(" - ", StringComparison.Ordinal)
        If cut <= 0 Then Return Nothing
        Dim stem = wanted.Substring(0, cut).Trim()
        Return items.FirstOrDefault(Function(x) String.Equals(If(getName(x), "").Trim(), stem, StringComparison.OrdinalIgnoreCase))
    End Function

    ' machine = "" → vaikepink Xpert 320 (BySofti tabelid); Xpert 150 → pingi enda tabel (PressTable) BySofti tabelist eespool.
    Public Function Evaluate(rows As List(Of Row), Optional machine As String = "") As List(Of Row)
        Dim data = BystronicData.LoadEmbedded()
        For Each r In rows
            Dim material = data.Material(r.Material)
            Dim die = FindByName(data.Dies, r.Die, Function(d) d.Name)
            Dim punch = FindByName(data.Punches, r.Punch, Function(p) p.Name)
            Dim beta = 180 - r.IncludedAngle
            If material Is Nothing OrElse die Is Nothing OrElse punch Is Nothing OrElse Not (beta > 0.001) Then Continue For
            Dim setup As New BendSetup With {.Material = material, .Thickness = r.Thickness, .Die = die, .Punch = punch, .Machine = machine}
            Dim flanges As New List(Of BendFlange) From {New BendFlange With {.Length = 100, .BendAngle = beta}, New BendFlange With {.Length = 100}}
            Dim result = BendCalculator.Calculate(flanges, DimensionMode.Outer, setup)
            r.Program = result.Bends(0).Deduction
            r.Source = result.Bends(0).Source.ToString()
            r.Reference = If(IsAcute(r), r.BySoft + 2 * (result.InnerRadius + r.Thickness) * (Math.Tan(beta * Math.PI / 360) - 1), r.BySoft)
        Next
        Return rows
    End Function

    Public Function Summary(rows As List(Of Row)) As Dictionary(Of String, (Bends As Integer, Mae As Double))
        Dim result As New Dictionary(Of String, (Bends As Integer, Mae As Double))
        For Each g In rows.Where(Function(r) r.Source IsNot Nothing).GroupBy(Function(r) r.Source)
            Dim n = g.Sum(Function(r) r.Count)
            result(g.Key) = (n, g.Sum(Function(r) r.Count * Math.Abs(r.Program - r.Reference)) / n)
        Next
        Return result
    End Function

    Private Function IsAcute(r As Row) As Boolean
        Return r.IncludedAngle < 89.99
    End Function

    Public Sub Run()
        Dim rows = Evaluate(Load())
        Dim total = rows.Sum(Function(r) r.Count)
        Dim measured = Summary(rows)
        Dim parts As New List(Of String)
        For Each item In Baseline
            Dim now As (Bends As Integer, Mae As Double) = Nothing
            If Not measured.TryGetValue(item.Key, now) Then now = (0, 0)
            If now.Bends < item.Value.Bends Then Throw New Exception($"BySofti painded: allikas {item.Key} võrreldi {now.Bends} painet, oodati vähemalt {item.Value.Bends}.")
            If now.Mae > item.Value.Mae + 0.0005 Then Throw New Exception($"BySofti painded: allika {item.Key} keskmine |viga| {now.Mae:0.000} mm > mõõdetud {item.Value.Mae:0.000} mm ({now.Bends} painet).")
            parts.Add($"{item.Key} {now.Bends} painet {now.Mae.ToString("0.00", CultureInfo.InvariantCulture)} mm")
        Next
        For Each extra In measured.Keys.Where(Function(k) Not Baseline.ContainsKey(k))
            Throw New Exception("BySofti painded: uus allikas " & extra & " — lisa see mõõdetud tasemetesse.")
        Next
        Dim acute = rows.Where(Function(r) r.Source IsNot Nothing AndAlso IsAcute(r)).ToList()
        Dim acuteBends = acute.Sum(Function(r) r.Count)
        Dim acuteMae = If(acuteBends = 0, 0.0, acute.Sum(Function(r) r.Count * Math.Abs(r.Program - r.Reference)) / acuteBends)
        Console.WriteLine($"PASS: BySofti päris painded ({total} painet, võrreldi {measured.Values.Sum(Function(v) v.Bends)}): " & String.Join("; ", parts) &
            $"; neist teravnurgad (BySoft puutujast teravnurgani) {acuteBends} painet {acuteMae.ToString("0.00", CultureInfo.InvariantCulture)} mm.")
        RunXpert150(rows)
    End Sub

    ' Sama andmestik pingiga Xpert 150. Iga painde kohta, mille võti (materjal, t, V, matriitsi ja templi raadius, nurk) on pingi
    ' tabelis (PressTable, Bending/Press/*.csv), peab allikas olema PressTable ja väärtus tabeli oma. Painded, mille võtit pingi
    ' tabelis ei ole üheski nurgas, peavad jääma täpselt samaks kui Xpert 320-l (BySofti tabel → mudel → valem), välja arvatud siis,
    ' kui pink arvutab ise DIN 6935 järgi (BendCalculator.Xpert150Din, 10.12.2026: BySofti tabelis teine templi raadius või tabel puudub;
    ' leitud pingi programmide tagapiiraja X-ist) — siis peab väärtus olema DIN-i oma.
    ' Sama võtme muu nurk (pingi tabelis ainult 90°) võib erineda ainult siis, kui 90° alus tuleb pingi tabelist.
    Private Sub RunXpert150(on320 As List(Of Row))
        Dim data = BystronicData.LoadEmbedded()
        Dim copy = on320.Select(Function(r) New Row With {.Material = r.Material, .Family = r.Family, .Thickness = r.Thickness, .Die = r.Die, .Punch = r.Punch,
            .IncludedAngle = r.IncludedAngle, .BySoft = r.BySoft, .Count = r.Count}).ToList()
        Dim on150 = Evaluate(copy, PressBrakeMachine.Xpert150Name)
        Dim press = 0, same = 0, sameKeyOther = 0, dinBends = 0, pressRows As New HashSet(Of String)
        For i = 0 To on150.Count - 1
            Dim a = on320(i), b = on150(i)
            If a.Source Is Nothing Then
                If b.Source IsNot Nothing Then Throw New Exception("Xpert 150: rida arvutati, aga Xpert 320-l mitte: " & b.Material & " " & b.Die & " " & b.Punch)
                Continue For
            End If
            Dim die = FindByName(data.Dies, b.Die, Function(d) d.Name)
            Dim punch = FindByName(data.Punches, b.Punch, Function(p) p.Name)
            Dim beta = 180 - b.IncludedAngle
            Dim hit = PressTable.Find(PressBrakeMachine.Xpert150Name, b.Material, b.Thickness, die.OpeningWidth, die.OpeningRadius, punch.Radius, beta)
            Dim anyAngle = PressTable.Find(PressBrakeMachine.Xpert150Name, b.Material, b.Thickness, die.OpeningWidth, die.OpeningRadius, punch.Radius, 90)
            If hit IsNot Nothing Then
                If b.Source <> "PressTable" OrElse Math.Abs(b.Program - hit.Deduction) > 0.0005 Then
                    Throw New Exception($"Xpert 150: {b.Material} t{b.Thickness} {b.Die} {b.Punch} {beta}° peab tulema pingi tabelist {hit.Deduction}, tuli {b.Source} {b.Program}.")
                End If
                press += b.Count
                pressRows.Add(hit.Material & " " & hit.ToString() & " " & hit.Angle.ToString(CultureInfo.InvariantCulture))
            ElseIf anyAngle Is Nothing Then
                Dim setup As New BendSetup With {.Material = data.Material(b.Material), .Thickness = b.Thickness, .Die = die, .Punch = punch, .Machine = PressBrakeMachine.Xpert150Name}
                Dim din = If(setup.Material Is Nothing, Nothing, BendCalculator.Xpert150Din(setup, BendCalculator.TableDeduction(setup, New List(Of String))))
                If din IsNot Nothing Then
                    Dim expected = BendCalculator.ModelDeduction(beta, din(0), din(1), b.Thickness)
                    If Math.Abs(b.Program - expected) > 0.0005 Then
                        Throw New Exception($"Xpert 150: {b.Material} t{b.Thickness} {b.Die} {b.Punch} {beta}° peab tulema pingi DIN-arvutusest {expected}, tuli {b.Source} {b.Program}.")
                    End If
                    dinBends += b.Count
                ElseIf b.Source <> a.Source OrElse Math.Abs(b.Program - a.Program) > 0.0005 Then
                    Throw New Exception($"Xpert 150: {b.Material} t{b.Thickness} {b.Die} {b.Punch} {beta}° ei ole pingi tabelis, aga erineb Xpert 320-st: {b.Source} {b.Program} vs {a.Source} {a.Program}.")
                End If
                same += b.Count
            Else
                If b.Source = "PressTable" OrElse Double.IsNaN(b.Program) Then Throw New Exception($"Xpert 150: {b.Material} t{b.Thickness} {b.Die} {b.Punch} {beta}°: pingi tabelis seda nurka ei ole, allikas {b.Source}.")
                sameKeyOther += b.Count
            End If
        Next
        If press = 0 Then Throw New Exception("Xpert 150: ükski BySofti paine ei kasutanud pingi tabelit (PressTable ei rakendu).")
        If press < MinXpert150PressBends Then Throw New Exception($"Xpert 150: pingi tabelist tuli {press} painet, oodati vähemalt {MinXpert150PressBends}.")
        Console.WriteLine($"PASS: BySofti painded pingil Xpert 150: pingi tabelist {press} painet ({pressRows.Count} tabelirida), pingi DIN-arvutusest {dinBends} painet, sama mis Xpert 320 {same} painet, sama võtme muu nurk {sameKeyOther} painet.")
    End Sub

    ' Mõõdetud 06.12.2026 (main b5b0615, xpert150_90.csv 77 rida): 176 BySofti painet (3 tabelirida) saab pingil Xpert 150 väärtuse pingi tabelist.
    ' 1.12.9 (+ xpert150_nurgad.csv 934 rida): 178 painet, 4 tabelirida.
    Private Const MinXpert150PressBends As Integer = 178

    ' Rea kaupa tulemus analüüsi jaoks (anonüümne: sama sisend + programmi väärtus ja allikas).
    Public Sub WriteReport(target As String)
        Dim rows = Evaluate(Load())
        Using writer As New StreamWriter(target, False, New UTF8Encoding(False))
            writer.WriteLine("materjal;pere;t;matriits;tempel;sisenurk;bysoft;arv;programm;allikas;vordlus")
            For Each r In rows
                writer.WriteLine(String.Join(";", r.Material, r.Family, r.Thickness.ToString(CultureInfo.InvariantCulture), r.Die, r.Punch,
                    r.IncludedAngle.ToString(CultureInfo.InvariantCulture), r.BySoft.ToString("0.000", CultureInfo.InvariantCulture),
                    r.Count.ToString(CultureInfo.InvariantCulture),
                    If(r.Source Is Nothing, "", r.Program.ToString("0.000", CultureInfo.InvariantCulture)), If(r.Source, "puudub"),
                    If(r.Source Is Nothing, "", r.Reference.ToString("0.000", CultureInfo.InvariantCulture))))
            Next
        End Using
    End Sub
End Module
