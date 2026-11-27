Imports System.Globalization
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports DxfSorter.Bending

' Painde kontroll (1.7.0): Bystronicu eksport (ZIP → GZIP → XML) loetakse; tabeli väärtused klapivad operaatorite käsitsi kirjutatud
' mahaarvamistega (ainult mahaarvamised, mõõdud on sünteetilised); täpne → lähim tööriist → interpoleeritud → valem; kinnitused eelistatud;
' CSV; pinnalaotuse DXF BEND-kihiga.
Friend Module BendRegression
    Private folder As String

    Public Sub Run()
        folder = Path.Combine(Path.GetTempPath(), "Bend-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            EmbeddedData()
            SyntheticTable()
            Verified()
            Csv()
            Export()
            Console.WriteLine("PASS: painde kontroll — Bystronicu eksport sisse ehitatud, tabel = operaatorite mahaarvamised (DC01 3/V16 4,85; S355MC 6/V32 r3 10,21; 5/V32 r3 9,06; 1.4401 5/V32 r1 9,28), välis-/sisemõõdud, lähim tööriist, interpoleerimine, ekstrapolatsioonita valem, kinnitused eelistatud, CSV, DXF BEND-kihiga.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception(message)
    End Sub

    Private Function Near(a As Double, b As Double, Optional tolerance As Double = 0.001) As Boolean
        Return Math.Abs(a - b) <= tolerance
    End Function

    Private Function Setup(data As BystronicData, material As String, t As Double, v As Double, rd As Double, rp As Double) As BendSetup
        Dim m = data.Material(material)
        Expect(m IsNot Nothing, "Materjal puudub: " & material)
        Return New BendSetup With {.Material = m, .Thickness = t, .Die = New DieTool With {.Name = "V" & v, .OpeningWidth = v, .OpeningRadius = rd}, .Punch = New PunchTool With {.Name = "P r" & rp, .Radius = rp}}
    End Function

    Private Sub EmbeddedData()
        Dim data = BystronicData.LoadEmbedded()
        Expect(data.Problems.Count = 0, "Sisse ehitatud andmete vead: " & String.Join("; ", data.Problems))
        Expect(data.Materials.Count = 13 AndAlso data.Dies.Count >= 25 AndAlso data.Punches.Count >= 15, $"Andmed: {data.Materials.Count} materjali, {data.Dies.Count} matriitsi, {data.Punches.Count} templit")
        Expect(data.Dies.Any(Function(d) Near(d.OpeningWidth, 32) AndAlso Near(d.OpeningRadius, 4)), "V32 r4 matriits puudub")
        ' Operaatorite käsitsi kirjutatud mahaarvamised (tabeli väärtus täpselt).
        For Each c In New(Material As String, T As Double, V As Double, Rd As Double, Rp As Double, Bd As Double)() {
                ("DC01", 3, 16, 2, 1, 4.85), ("S355MC", 6, 32, 4, 3, 10.21), ("S355MC", 5, 32, 4, 3, 9.06), ("1.4401", 5, 32, 4, 1, 9.28), ("DC01", 1, 10, 0.5, 1, 2.21), ("1.4301", 1, 6, 0.75, 1, 1.96)}
            Dim s = Setup(data, c.Material, c.T, c.V, c.Rd, c.Rp)
            Dim r = BendCalculator.Calculate(New Double() {100, 200}, DimensionMode.Outer, s)
            Expect(r.Value.Source = BendSource.TableExact AndAlso Near(r.Value.Deduction, c.Bd), $"{c.Material} t{c.T} V{c.V}: oodati {c.Bd}, sai {r.Value.Deduction} ({r.Value.Source})")
            Expect(Near(r.FlatLength, 300 - c.Bd), "Pinnalaotus 100+200")
        Next
        ' Sisemõõdud: DC01 3 mm V16, sise 20 + 40 → välis 23 + 43 = 66 − 4,85 = 61,15.
        Dim inner = BendCalculator.Calculate(New Double() {20, 40}, DimensionMode.Inner, Setup(data, "DC01", 3, 16, 2, 1))
        Expect(Near(inner.FlatLength, 61.15), "Sisemõõdud: " & inner.FlatLength)
        ' U-profiil S355MC 5 mm V32 r3: 60 + 100 + 60 − 2 × 9,06 = 201,88; painde jooned 55,47 ja 146,41.
        Dim u = BendCalculator.Calculate(New Double() {60, 100, 60}, DimensionMode.Outer, Setup(data, "S355MC", 5, 32, 4, 3))
        Expect(Near(u.FlatLength, 201.88) AndAlso u.BendLines.Length = 2 AndAlso Near(u.BendLines(0), 55.47) AndAlso Near(u.BendLines(1), 146.41), $"U-profiil: {u.FlatLength} / {String.Join(",", u.BendLines)}")
        ' Kasutaja kaust ilma failideta → sisse ehitatud andmed.
        Expect(BystronicData.LoadDefault(Path.Combine(folder, "tühi")).Materials.Count = 13, "Tühi kasutaja kaust peab andma sisse ehitatud andmed")
    End Sub

    ' Sünteetiline BySoft 7 tabel kasutaja kaustas: TEST, t2 ja t3 V16 r2 rp1 (90°: 3,6 ja 5,0), t3 V16 r2 rp3 (5,2).
    Private Function WriteTable(target As String) As String
        Dim xml = "<?xml version=""1.0"" encoding=""utf-8""?><BendingMaterial Name=""TEST"" TensileStrength=""400"" xmlns:box=""http://www.bystronic.com/bysoft7/scheme""><Tables>" &
            Table(2, 16, 2, 1, 3.6) & Table(3, 16, 2, 1, 5.0) & Table(3, 16, 2, 3, 5.2) & "</Tables></BendingMaterial>"
        Dim box As Byte()
        Using memory As New MemoryStream
            Using gzip As New GZipStream(memory, CompressionLevel.Optimal, True)
                Dim bytes = Encoding.UTF8.GetBytes(xml)
                gzip.Write(bytes, 0, bytes.Length)
            End Using
            box = memory.ToArray()
        End Using
        Directory.CreateDirectory(target)
        Dim fileName = Path.Combine(target, "TEST.bendingmaterialx")
        Using zip = ZipFile.Open(fileName, ZipArchiveMode.Create)
            Using entry = zip.CreateEntry("TEST.box").Open()
                entry.Write(box, 0, box.Length)
            End Using
        End Using
        Return fileName
    End Function

    Private Function Table(t As Double, v As Double, rd As Double, rp As Double, dx90 As Double) As String
        Dim inv = CultureInfo.InvariantCulture
        Return String.Format(inv, "<BendingMaterialTable SheetThickness=""{0}"" PunchRadius=""{3}"" DieOpeningWidth=""{1}"" DieOpeningRadius=""{2}""><Entries><BendingMaterialTableEntry BendAngle=""90"" MValue=""1"" DeltaX=""{4}"" /><BendingMaterialTableEntry BendAngle=""120"" MValue=""1"" DeltaX=""1.5"" /></Entries></BendingMaterialTable>", t, v, rd, rp, dx90)
    End Function

    Private Function SyntheticData() As BystronicData
        Dim user = Path.Combine(folder, "kasutaja")
        If Not File.Exists(Path.Combine(user, BystronicData.FolderName, "TEST.bendingmaterialx")) Then WriteTable(Path.Combine(user, BystronicData.FolderName))
        Dim data = BystronicData.LoadDefault(user)
        Expect(data.Materials.Count = 1 AndAlso data.Materials(0).Name = "TEST" AndAlso data.Materials(0).Tables.Count = 3, "Kasutaja kausta tabel peab asendama sisse ehitatud tabelid")
        Expect(data.Dies.Count > 0 AndAlso data.Punches.Count > 0, "Tööriistad tulevad programmist, kui kasutaja kaustas neid pole")
        Return data
    End Function

    Private Sub SyntheticTable()
        Dim data = SyntheticData()
        ' L-profiil 50 + 50, t2: 100 − 3,6 = 96,4, painde joon 48,2.
        Dim l = BendCalculator.Calculate(New Double() {50, 50}, DimensionMode.Outer, Setup(data, "TEST", 2, 16, 2, 1))
        Expect(Near(l.FlatLength, 96.4) AndAlso Near(l.BendLines(0), 48.2) AndAlso l.Warnings.Count = 0, $"L: {l.FlatLength} {l.BendLines(0)} {String.Join("|", l.Warnings)}")
        ' Sisemõõdud U 46 + 96 + 46 (t2) = välis 48 + 100 + 48 = 196 − 7,2 = 188,8.
        Dim u = BendCalculator.Calculate(New Double() {46, 96, 46}, DimensionMode.Inner, Setup(data, "TEST", 2, 16, 2, 1))
        Expect(Near(u.FlatLength, 188.8), "U sisemõõdud: " & u.FlatLength)
        ' Lähim tööriist: rp 2 → tabel rp1 või rp3 (lähim on võrdne; valitakse esimene lähim) + hoiatus.
        Dim nearTool = BendCalculator.Calculate(New Double() {50, 50}, DimensionMode.Outer, Setup(data, "TEST", 3, 16, 2, 2.5))
        Expect(nearTool.Value.Source = BendSource.TableNearTool AndAlso Near(nearTool.Value.Deduction, 5.2) AndAlso nearTool.Warnings.Any(Function(w) w.Contains("templi raadius")), "Lähim tempel: " & nearTool.Value.Deduction)
        ' Interpoleerimine: t2,5 → 4,3.
        Dim mid = BendCalculator.Calculate(New Double() {50, 50}, DimensionMode.Outer, Setup(data, "TEST", 2.5, 16, 2, 1))
        Expect(mid.Value.Source = BendSource.TableInterpolated AndAlso Near(mid.Value.Deduction, 4.3) AndAlso mid.Warnings.Any(Function(w) w.Contains("interpoleeritud")), "Interpoleerimine: " & mid.Value.Deduction)
        ' Väljaspool tabelit: t4 → valem + hoiatus, ei ekstrapoleerita.
        Dim outside = BendCalculator.Calculate(New Double() {80, 80}, DimensionMode.Outer, Setup(data, "TEST", 4, 16, 2, 1))
        Expect(outside.Value.Source = BendSource.Formula AndAlso Near(outside.Value.Deduction, BendCalculator.FormulaDeduction(4, 16)) AndAlso outside.Warnings.Any(Function(w) w.Contains("ei ekstrapoleerita")), "Valem: " & outside.Value.Deduction)
        ' Valem: t2, V16 → ri = 2,667; 2·4,667 − π/2·(2,667 + 0,88) = 3,762.
        Expect(Near(BendCalculator.FormulaDeduction(2, 16), 3.762, 0.002), "Valemi väärtus " & BendCalculator.FormulaDeduction(2, 16))
        ' Kontrollid.
        Expect(BendCalculator.Validate(New Double() {50}, Setup(data, "TEST", 2, 16, 2, 1)) IsNot Nothing, "Üks äär peab andma vea")
        Expect(BendCalculator.Validate(New Double() {50, 0}, Setup(data, "TEST", 2, 16, 2, 1)) IsNot Nothing, "Null-äär peab andma vea")
        Expect(BendCalculator.Validate(New Double() {50, 50}, Setup(data, "TEST", 0, 16, 2, 1)) IsNot Nothing, "Paksus 0 peab andma vea")
        Dim shortFlange = BendCalculator.Calculate(New Double() {8, 50}, DimensionMode.Outer, Setup(data, "TEST", 2, 16, 2, 1))
        Expect(shortFlange.Warnings.Any(Function(w) w.Contains("liiga lühike")), "Lühike äär peab andma hoiatuse")
        Expect(BendCalculator.ParseSegments("50 100,5+50").SequenceEqual(New Double() {50, 100.5, 50}), "Äärte tekst")
    End Sub

    Private Sub Verified()
        Dim data = SyntheticData()
        Dim s = Setup(data, "TEST", 2, 16, 2, 1)
        Dim csv = Path.Combine(folder, "kinnitused", VerifiedBends.FileName)
        ' Sama detail 50/100/50: kinnitatud 193,2 (tabel annaks 192,8).
        VerifiedBends.Append(csv, New VerifiedRecord With {.Date = New DateTime(2026, 11, 20), .Material = "TEST", .Thickness = 2, .DieWidth = 16, .DieRadius = 2, .PunchRadius = 1, .DieName = "V16", .PunchName = "P", .Mode = DimensionMode.Outer, .Segments = New Double() {50, 100, 50}, .FlatLength = 193.2, .Who = "Mati", .Note = "sobis; proovitud"})
        Dim verified = VerifiedBends.Load(csv)
        Expect(verified.Problems.Count = 0 AndAlso verified.Records.Count = 1 AndAlso verified.Records(0).Note = "sobis; proovitud", "CSV lugemine")
        Dim same = BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, s, verified)
        Expect(same.Value.Source = BendSource.VerifiedPart AndAlso Near(same.FlatLength, 193.2) AndAlso Near(same.TableValue.Deduction, 3.6), "Kinnitatud detail: " & same.FlatLength)
        ' Teine detail: kinnituste mediaan 3,4 → 40/80/40: 160 − 6,8 = 153,2.
        Dim other = BendCalculator.Calculate(New Double() {40, 80, 40}, DimensionMode.Outer, s, verified)
        Expect(other.Value.Source = BendSource.VerifiedRecords AndAlso Near(other.FlatLength, 153.2), "Kinnituste mahaarvamine: " & other.FlatLength)
        ' Teine kinnitus 3,8 → mediaan 3,6, vahemik > 0,3 → hoiatus.
        VerifiedBends.Append(csv, New VerifiedRecord With {.Date = New DateTime(2026, 11, 21), .Material = "TEST", .Thickness = 2, .DieWidth = 16, .DieRadius = 2, .PunchRadius = 1, .Mode = DimensionMode.Outer, .Segments = New Double() {60, 60}, .FlatLength = 116.2})
        verified = VerifiedBends.Load(csv)
        Dim spread = BendCalculator.Calculate(New Double() {40, 80, 40}, DimensionMode.Outer, s, verified)
        Expect(Near(spread.Value.Deduction, 3.6) AndAlso spread.Warnings.Any(Function(w) w.Contains("erinevad")), "Kinnituste vahemiku hoiatus")
        ' Teise paksuse kinnitus ei mõjuta.
        Dim t3 = BendCalculator.Calculate(New Double() {50, 50}, DimensionMode.Outer, Setup(data, "TEST", 3, 16, 2, 1), verified)
        Expect(t3.Value.Source = BendSource.TableExact, "Teise paksuse kinnitus ei tohi mõjuda")
    End Sub

    Private Sub Csv()
        Dim fileName = Path.Combine(folder, "vigane.csv")
        File.WriteAllText(fileName, VerifiedBends.Header & vbCrLf & "2026-11-20;TEST;2,0;16;2;1;V16;P;sise;50|50;93,2;;" & vbCrLf & "2026-11-20;TEST;abc;16;2;1;V16;P;valis;50|50;96;;" & vbCrLf & "liiga;vähe" & vbCrLf, New UTF8Encoding(True))
        Dim loaded = VerifiedBends.Load(fileName)
        Expect(loaded.Records.Count = 1 AndAlso loaded.Records(0).Mode = DimensionMode.Inner AndAlso Near(loaded.Records(0).Thickness, 2) AndAlso Near(loaded.Records(0).FlatLength, 93.2), "Koma ja sisemõõdud CSV-s")
        Expect(loaded.Problems.Count = 2 AndAlso loaded.Problems(0).StartsWith("rida 3"), "Vigased read: " & String.Join("; ", loaded.Problems))
        Expect(VerifiedBends.Load(Path.Combine(folder, "puudub.csv")).Records.Count = 0, "Puuduv fail on tühi")
    End Sub

    Private Sub Export()
        Dim data = SyntheticData()
        Dim result = BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, Setup(data, "TEST", 2, 16, 2, 1))
        Dim target = Path.Combine(folder, "dxf")
        Dim written = FlatPatternExport.Export(result, 300, target, "nurk/1", 2)
        Expect(Path.GetFileName(written) = "nurk-1_2mm_L192.8.dxf", "Failinimi: " & Path.GetFileName(written))
        Dim document = netDxf.DxfDocument.Load(written)
        Dim lines = document.Entities.Lines.ToList()
        Dim bends = lines.Where(Function(l) l.Layer.Name = FlatPatternExport.BendLayer).Select(Function(l) l.StartPoint.X).OrderBy(Function(x) x).ToList()
        Expect(lines.Count = 6 AndAlso bends.Count = 2 AndAlso Near(bends(0), 48.2) AndAlso Near(bends(1), 144.6), "DXF painde jooned: " & String.Join(",", bends))
        Expect(document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters, "Ühik mm")
        Expect(lines.Any(Function(l) l.Layer.Name = "0" AndAlso Near(l.EndPoint.X, 192.8) AndAlso Near(l.EndPoint.Y, 300)), "Ristkülik 192,8 × 300")
        Dim before = File.ReadAllBytes(written)
        Try
            FlatPatternExport.Export(result, 300, target, "nurk/1", 2)
            Throw New Exception("Olemasolevat faili ei tohi üle kirjutada")
        Catch ex As IOException
        End Try
        Expect(before.SequenceEqual(File.ReadAllBytes(written)), "Olemasolev fail muutus")
    End Sub
End Module
