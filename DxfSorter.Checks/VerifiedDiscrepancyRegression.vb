Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.Bending

' Kinnituste lahknevuste aruanne (VerifiedDiscrepancies): kinnitatud.csv read, mis erinevad tabeli väärtusest üle 0,3 mm painde kohta,
' koondatuna seadistuse kaupa. Sünteetilised kinnitused sisse ehitatud tabelite vastu; lõpus (ainult info) selle arvuti kinnitatud.csv aruanne.
Friend Module VerifiedDiscrepancyRegression

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception(message)
    End Sub

    Private Function Near(a As Double, b As Double, Optional tolerance As Double = 0.001) As Boolean
        Return Math.Abs(a - b) <= tolerance
    End Function

    Private Function Record(machine As String, material As String, t As Double, v As Double, rd As Double, rp As Double, segments As Double(), flat As Double,
                            Optional angles As Double() = Nothing) As VerifiedRecord
        Return New VerifiedRecord With {.Date = New DateTime(2026, 12, 6), .Machine = machine, .Material = material, .Thickness = t, .DieWidth = v, .DieRadius = rd,
            .PunchRadius = rp, .Mode = DimensionMode.Outer, .Segments = segments, .FlatLength = flat, .Angles = angles}
    End Function

    Public Sub Run()
        Dim data = BystronicData.LoadEmbedded()
        Dim savedRules = BendRules.Active
        Try
            BendRules.Active = BendRules.LoadEmbedded()
            Dim verified As New VerifiedBends
            ' S355MC 3 mm V16 r2/r1: BySofti tabel 5,33 (Xpert 320), pingi tabel 4,97 (Xpert 150). Mõõdetud 4,97 → 320-l −0,36.
            verified.Records.Add(Record("Xpert 320", "S355MC", 3, 16, 2, 1, {50.0, 100.0, 50.0}, 200 - 2 * 4.97))
            verified.Records.Add(Record("Xpert 320", "S355MC", 3, 16, 2, 1, {60.0, 100.0, 60.0}, 220 - 2 * 5.3))
            verified.Records.Add(Record("Xpert 150", "S355MC", 3, 16, 2, 1, {50.0, 100.0, 50.0}, 200 - 2 * 4.97))
            ' DC01 3 mm V16 r2/r1: tabel 4,85, mõõdetud 4,90 → piiri sees.
            verified.Records.Add(Record("", "DC01", 3, 16, 2, 1, {50.0, 100.0, 50.0}, 200 - 2 * 4.9))
            ' DC01 muu nurk (60°): tabeli väärtus + 0,5 → lahknev.
            Dim angleSetup = VerifiedDiscrepancies.SetupFor(Record("", "DC01", 3, 16, 2, 1, {80.0, 120.0}, 0, {60.0}), data)
            Dim angleTable = BendCalculator.Calculate(New List(Of BendFlange) From {New BendFlange With {.Length = 80, .BendAngle = 60, .Up = True}, New BendFlange With {.Length = 120}},
                DimensionMode.Outer, angleSetup).TableValues(0).Deduction
            verified.Records.Add(Record("", "DC01", 3, 16, 2, 1, {80.0, 120.0}, 200 - (angleTable + 0.5), {60.0}))
            ' Materjal, mida programmis ei ole.
            verified.Records.Add(Record("", "POLE OLEMAS", 3, 16, 2, 1, {50.0, 100.0, 50.0}, 190))

            Dim report = VerifiedDiscrepancies.Build(verified, data)
            Expect(report.Skipped.Count = 1 AndAlso report.Skipped(0).Problem.Contains("materjal puudub"), "Vahele jäetud read: " & report.Skipped.Count)
            Expect(report.Groups.Count = 3, "Seadistusi: " & report.Groups.Count)
            Dim listed = report.Discrepant
            Expect(listed.Count = 2, "Lahknevaid seadistusi: " & listed.Count & " — " & String.Join(" | ", report.Lines()))
            Dim s320 = listed.Single(Function(g) g.Material = "S355MC")
            Expect(s320.Machine = "Xpert 320" AndAlso s320.Items.Count = 2 AndAlso s320.Over.Count = 1 AndAlso Near(s320.Over(0).Difference, -0.36) AndAlso
                Near(s320.Over(0).Table, 5.33) AndAlso s320.Sources.Contains("Bystronicu tabel"), "S355MC Xpert 320: " & s320.Over.Count & " " & s320.MeanDifference)
            Dim dcAngle = listed.Single(Function(g) g.Material = "DC01")
            Expect(dcAngle.Over.Count = 1 AndAlso Near(dcAngle.Over(0).Difference, 0.5) AndAlso dcAngle.Items.Count = 2, "DC01 muu nurk: " & dcAngle.Over.Count)
            ' Xpert 150 kinnitus võrreldakse pingi tabeliga (4,97) → ei ole lahknev.
            Dim x150 = report.Groups.Single(Function(g) g.Machine = "Xpert 150")
            Expect(x150.Over.Count = 0 AndAlso Near(x150.Items(0).Table, 4.97) AndAlso x150.Sources = "Pingi paindetabel", "Xpert 150 kinnitus pingi tabeli vastu: " & x150.Items(0).Table)
            Expect(listed(0).Material = "DC01", "Suurim lahknevus ees")
            Dim lines = report.Lines()
            Expect(lines.Count = 2 AndAlso lines.Any(Function(l) l.Contains("S355MC") AndAlso l.Contains("1/2 kinnitust") AndAlso l.Contains("Xpert 320")), "Aruande read: " & String.Join(" | ", lines))
            ' Piir on parameeter.
            Expect(VerifiedDiscrepancies.Build(verified, data, 0.6).Discrepant.Count = 0, "Piir 0,6 mm")
            Expect(VerifiedDiscrepancies.Build(verified, data, 0.04).Discrepant.Count = 2, "Piir 0,04 mm")
            ' CSV.
            Dim csv = Path.Combine(Path.GetTempPath(), "lahknevused-" & Guid.NewGuid().ToString("N") & ".csv")
            Try
                report.WriteCsv(csv)
                Dim csvLines = File.ReadAllLines(csv, Encoding.UTF8)
                Expect(csvLines.Length = 3 AndAlso csvLines(0) = VerifiedDiscrepancies.CsvHeader AndAlso csvLines(2).StartsWith("Xpert 320;S355MC;3;16;2;1;;;2;1;"), "CSV: " & String.Join(" | ", csvLines))
            Finally
                File.Delete(csv)
            End Try
            ' Tühi fail ja puuduvad andmed.
            Expect(VerifiedDiscrepancies.Build(New VerifiedBends, data).Groups.Count = 0 AndAlso VerifiedDiscrepancies.Build(Nothing, data).Groups.Count = 0, "Tühi kinnitatud.csv")
        Finally
            BendRules.Active = savedRules
        End Try
        BendWarning()
        Console.WriteLine("PASS: kinnituste lahknevused — üle 0,3 mm painde kohta seadistuse kaupa (Xpert 320 S355MC 3/V16 −0,36), pingi tabeli järgi (Xpert 150 4,97 ei ole lahknev), muu nurk, piir, CSV, puuduv materjal.")
        PrintLocal()
    End Sub

    ' Joonestaja hoiatus painde tulemuses: tabeliväärtus vs kinnitatud mõõt sama seadistuse jaoks (üle 0,3 mm painde kohta), üks rida seadistuse kohta.
    Private Sub BendWarning()
        Dim data = BystronicData.LoadEmbedded()
        Dim savedRules = BendRules.Active
        Try
            BendRules.Active = BendRules.LoadEmbedded()
            Dim setup = VerifiedDiscrepancies.SetupFor(Record("Xpert 320", "S355MC", 3, 16, 2, 1, {50.0, 100.0, 50.0}, 0), data)
            Dim threeBends As New List(Of BendFlange) From {New BendFlange With {.Length = 40, .BendAngle = 90, .Up = True}, New BendFlange With {.Length = 80, .BendAngle = 90, .Up = True},
                New BendFlange With {.Length = 80, .BendAngle = 90, .Up = True}, New BendFlange With {.Length = 40}}
            ' Tabel 5,33, kinnitus 4,97 → +0,36: hoiatus, üks kord, kuigi painded on kolm.
            Dim far As New VerifiedBends
            far.Records.Add(Record("Xpert 320", "S355MC", 3, 16, 2, 1, {50.0, 100.0, 50.0}, 200 - 2 * 4.97))
            Dim warned = BendCalculator.Calculate(threeBends, DimensionMode.Outer, setup, far)
            Dim lines = warned.Warnings.Where(Function(w) w.StartsWith("Selle seadistuse tabeliväärtus erineb kinnitatud mõõdust")).ToList()
            Expect(lines.Count = 1 AndAlso lines(0).Contains("0,36") OrElse lines.Count = 1 AndAlso lines(0).Contains("0.36"), "Joonestaja hoiatus: " & String.Join(" | ", warned.Warnings))
            Expect(lines(0).Contains("Bystronicu tabel") AndAlso lines(0).Contains("kinnitatud mõõtu") AndAlso Not warned.Warnings.Any(Function(w) w.StartsWith("Kinnitus erineb tabelist")),
                "Hoiatus nimetab tabeli ja ei kordu: " & String.Join(" | ", warned.Warnings))
            ' Kinnitus 5,10 → 0,23 ≤ 0,3: hoiatust ei ole.
            Dim near As New VerifiedBends
            near.Records.Add(Record("Xpert 320", "S355MC", 3, 16, 2, 1, {50.0, 100.0, 50.0}, 200 - 2 * 5.1))
            Expect(Not BendCalculator.Calculate(threeBends, DimensionMode.Outer, setup, near).Warnings.Any(Function(w) w.Contains("kinnitatud mõõdust")), "Vahe 0,23 mm: hoiatust ei tohi olla")
            ' Teise pingi kinnitus ei mõju (Xpert 150 kasutab oma tabelit 4,97 ja selle pingi kinnitust ei ole).
            Dim other = VerifiedDiscrepancies.SetupFor(Record("Xpert 150", "S355MC", 3, 16, 2, 1, {50.0, 100.0, 50.0}, 0), data)
            Expect(Not BendCalculator.Calculate(threeBends, DimensionMode.Outer, other, far).Warnings.Any(Function(w) w.Contains("kinnitatud mõõdust")), "Teise pingi kinnitus ei anna hoiatust")
            ' Kinnituseta: hoiatust ei ole.
            Expect(Not BendCalculator.Calculate(threeBends, DimensionMode.Outer, setup).Warnings.Any(Function(w) w.Contains("kinnitatud mõõdust")), "Kinnituseta hoiatust ei ole")
        Finally
            BendRules.Active = savedRules
        End Try
    End Sub

    ' Ainult info: selle arvuti kinnitatud.csv (%LOCALAPPDATA%\DxfSorter\Painutus) aruanne. Ei kuku.
    Public Sub PrintLocal(Optional fileName As String = Nothing, Optional csvTarget As String = Nothing)
        Dim userFolder = BystronicData.DefaultFolder()
        Dim path = If(fileName, IO.Path.Combine(userFolder, VerifiedBends.FileName))
        If Not File.Exists(path) Then
            Console.WriteLine("INFO: kinnituste lahknevused — " & path & " puudub.")
            Return
        End If
        Dim verified = VerifiedBends.Load(path)
        Dim data = BystronicData.LoadDefault(userFolder)
        Dim savedRules = BendRules.Active
        Dim report As VerifiedDiscrepancies.Report
        Try
            BendRules.Active = BendRules.LoadDefault(userFolder)
            report = VerifiedDiscrepancies.Build(verified, data)
        Finally
            BendRules.Active = savedRules
        End Try
        Dim lines = report.Lines()
        Console.WriteLine($"INFO: kinnituste lahknevused — {path}: {verified.Records.Count} kinnitust, {report.Groups.Count} seadistust, üle {report.Limit.ToString("0.0", CultureInfo.InvariantCulture)} mm painde kohta {lines.Count}" &
            If(report.Skipped.Count > 0, $", vahele jäi {report.Skipped.Count} rida", "") & If(verified.Problems.Count > 0, $", vigaseid ridu {verified.Problems.Count}", "") & ".")
        For Each line In lines
            Console.WriteLine("  " & line)
        Next
        For Each skipped In report.Skipped
            Console.WriteLine("  vahele: " & skipped.Record.Material & " " & skipped.Record.Thickness.ToString(CultureInfo.InvariantCulture) & " mm — " & skipped.Problem)
        Next
        If csvTarget IsNot Nothing Then
            report.WriteCsv(csvTarget)
            Console.WriteLine("INFO: aruanne kirjutatud: " & csvTarget)
        End If
    End Sub
End Module
