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
            PressConfiguration()
            BySoftRoundTrip()
            EmbeddedData()
            SyntheticTable()
            Verified()
            Angles()
            Geometry()
            Csv()
            Export()
            Sketch()
            Status()
            InputAndProtocol()
            DrawingProfile()
            Picking()
            Unknown()
            ShopRules()
            OperatorTools()
            MeasuredSymmetricU()
            Xpert150PressTable()
            Xpert150SourceOrder()
            Xpert150Angles()
            Xpert320Measured()
            PdfScaleAndPage()
            Console.WriteLine("PASS: painde kontroll — Bystronicu eksport sisse ehitatud, tabel = operaatorite mahaarvamised (DC01 3/V16 4,85; S355MC 6/V32 r3 10,21; 5/V32 r3 9,06; 1.4401 5/V32 r1 9,28), välis-/sisemõõdud, lähim tööriist, interpoleerimine, ekstrapolatsioonita valem, kinnitused eelistatud, CSV, DXF BEND-kihiga; nurgad tabeli ridadest ja ridade vahelt, S355MC puutuja-read, templi raadius, jõud, tööriista nurgapiir, 3D ristlõige, võrk ja projektsioon.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    ' 1.13.32 (DxfSorter.Import/PdfBendMarks): lahtilaotuse vaate mõõtkava kahe üldmõõdu keskmisest on ebakindel, kui küljed annavad
    ' üle 1 % erineva teguri (märkus + ScaleUncertain, väärtus ei muutu); mitme lehega PDF-is öeldakse valitud leht.
    Private Sub PdfScaleAndPage()
        Dim view As New DxfSorter.Import.PdfBendMarks With {.HasBox = True, .BoxMinX = 100, .BoxMinY = 100, .BoxMaxX = 400, .BoxMaxY = 300, .OverallX = 120, .OverallY = 82}
        Dim uneven = view.ViewScale(Double.NaN, 0, 0)
        Expect(Near(uneven, (120 / 300.0 + 82 / 200.0) / 2, 0.000001) AndAlso view.ScaleUncertain AndAlso view.ViewNotes.Count = 1 AndAlso
               view.ViewNotes(0).Contains("mõõtkava on ebakindel") AndAlso view.ViewNotes(0).Contains("2,5 %"), "PDF mõõtkava: 2,5 % vahe peab andma märkuse: " & String.Join("|", view.ViewNotes))
        view.ViewScale(Double.NaN, 0, 0)
        Expect(view.ViewNotes.Count = 1, "PDF mõõtkava: märkus ei tohi korduda")
        view.OverallY = 80.6
        Expect(Near(view.ViewScale(Double.NaN, 0, 0), (0.4 + 0.403) / 2, 0.000001) AndAlso Not view.ScaleUncertain AndAlso view.ViewNotes.Count = 0, "PDF mõõtkava: 0,75 % vahe ei anna märkust")
        ' Tavaline mõõtkava (1:1 = 25,4/72) ühe üldmõõdu järgi võetakse täpselt nagu enne, ka siis, kui teine mõõt on teise servani.
        view.OverallX = 300 * 25.4 / 72
        view.OverallY = 90
        Expect(Near(view.ViewScale(Double.NaN, 0, 0), 25.4 / 72, 0.000001) AndAlso Not view.ScaleUncertain AndAlso view.ViewNotes.Count = 0, "PDF mõõtkava: tavaline mõõtkava jääb täpseks")
        Expect(DxfSorter.Import.PdfBendMarks.PageChoiceNote(2, 2, True).Contains("2 lehte") AndAlso DxfSorter.Import.PdfBendMarks.PageChoiceNote(2, 2, True).Contains("loeti lehelt 2") AndAlso
               Not DxfSorter.Import.PdfBendMarks.PageChoiceNote(4, 1, True).Contains("ainult esimest") AndAlso DxfSorter.Import.PdfBendMarks.PageChoiceNote(7, 3, True).Contains("ainult esimest 4 lehte") AndAlso
               DxfSorter.Import.PdfBendMarks.PageChoiceNote(3, 1, False).Contains("ei leitud"), "PDF lehe märkuse tekst")
        ' Tühjade lehtedega PDF: kaks lehte → märkus ja lehtede arv; üks leht → märkust ei ole; etteantud lehe korral märkust ei lisata.
        Dim twoPages = Path.Combine(folder, "kaks-lehte.pdf"), onePage = Path.Combine(folder, "yks-leht.pdf")
        File.WriteAllBytes(twoPages, EmptyPdf(2))
        File.WriteAllBytes(onePage, EmptyPdf(1))
        Dim picked = DxfSorter.Import.PdfBendMarks.Read(twoPages)
        Expect(picked.PageCount = 2 AndAlso picked.PageNumber = 1 AndAlso picked.Notes.Where(Function(n) n.Contains("PDF-is on 2 lehte")).Count() = 1, "Kahe lehega PDF: " & String.Join("|", picked.Notes))
        Dim askedPage = DxfSorter.Import.PdfBendMarks.Read(twoPages, 2)
        Expect(askedPage.PageCount = 2 AndAlso askedPage.PageNumber = 2 AndAlso Not askedPage.Notes.Any(Function(n) n.Contains("lehte:")), "Etteantud leht: " & String.Join("|", askedPage.Notes))
        Dim lone = DxfSorter.Import.PdfBendMarks.Read(onePage)
        Expect(lone.PageCount = 1 AndAlso Not lone.Notes.Any(Function(n) n.Contains("lehte:")), "Ühe lehega PDF: " & String.Join("|", lone.Notes))
    End Sub

    ' Väikseim PDF tühjade A4 lehtedega (ristviidete tabel õigete nihetega).
    Private Function EmptyPdf(pages As Integer) As Byte()
        Dim body As New StringBuilder("%PDF-1.4" & vbLf)
        Dim offsets As New List(Of Integer)
        Dim add = Sub(content As String)
                      offsets.Add(body.Length)
                      body.Append((offsets.Count).ToString(CultureInfo.InvariantCulture) & " 0 obj" & vbLf & content & vbLf & "endobj" & vbLf)
                  End Sub
        add("<< /Type /Catalog /Pages 2 0 R >>")
        add("<< /Type /Pages /Kids [" & String.Join(" ", Enumerable.Range(3, pages).Select(Function(n) n.ToString(CultureInfo.InvariantCulture) & " 0 R")) & "] /Count " & pages.ToString(CultureInfo.InvariantCulture) & " >>")
        For page = 1 To pages
            add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << >> >>")
        Next
        Dim xref = body.Length
        body.Append("xref" & vbLf & "0 " & (offsets.Count + 1).ToString(CultureInfo.InvariantCulture) & vbLf & "0000000000 65535 f " & vbLf)
        For Each offset In offsets
            body.Append(offset.ToString("0000000000", CultureInfo.InvariantCulture) & " 00000 n " & vbLf)
        Next
        body.Append("trailer" & vbLf & "<< /Size " & (offsets.Count + 1).ToString(CultureInfo.InvariantCulture) & " /Root 1 0 R >>" & vbLf & "startxref" & vbLf & xref.ToString(CultureInfo.InvariantCulture) & vbLf & "%%EOF" & vbLf)
        Return Encoding.ASCII.GetBytes(body.ToString())
    End Function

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

    Private Sub PressConfiguration()
        Dim localFolder = Path.Combine(folder, "press-settings")
        Dim original = PressSettings.Active
        Try
            Dim fixture = PressSettings.CreateDefault()
            Dim shop As New PressProfile With {.Manufacturer = "TRUMPF", .Name = "Testpink", .ForceTons = 80, .WorkingLengthMm = 1250}
            Dim row As New PressTable.Row With {.Material = "DC01", .Thickness = 3, .DieWidth = 16, .DieRadius = 2,
                .PunchRadius = 1, .Angle = 60, .Deduction = 2.45, .IsCustom = True}
            shop.Table.Add(row)
            fixture.Machines.Add(shop)
            Dim firstBackup = fixture.Save(localFolder)
            Dim oldVersion = PressSettings.Load(localFolder)
            Dim stale = PressSettings.Load(localFolder)
            Expect(oldVersion.Find(shop.Name).Table.Single().Deduction = 2.45 AndAlso File.Exists(firstBackup), "Pingi tabel salvestub ja esimesest seisust tekib varukoopia")
            row.Deduction = 2.85
            Dim secondBackup = fixture.Save(localFolder)
            Expect(File.Exists(secondBackup) AndAlso firstBackup <> secondBackup, "Igal salvestusel tekib uus varukoopia")
            Try
                stale.Save(localFolder)
                Throw New Exception("Vana seadistus kirjutas uuema versiooni üle.")
            Catch ex As IOException
            End Try
            fixture.LoadBackup(secondBackup)
            Dim thirdBackup = fixture.Save(localFolder)
            Dim backup = PressSettings.CreateDefault()
            backup.LoadBackup(thirdBackup)
            Expect(Near(backup.Find(shop.Name).Table.Single().Deduction, 2.85), "Taastamine säilitab enne seda kehtinud versiooni")
            PressSettings.Active = PressSettings.Load(localFolder)
            Dim data = BystronicData.LoadEmbedded()
            Dim configured = Setup(data, "DC01", 3, 16, 2, 1)
            configured.Machine = shop.Name
            Dim calculated = BendCalculator.Calculate(Flanges(100, 60, 200), DimensionMode.Outer, configured)
            Expect(calculated.Value.Source = BendSource.PressTable AndAlso Near(calculated.Value.Deduction, 2.45),
                "Valitud pingi käsitsi lisatud 60° rida jõuab arvutusse")
            Expect(BendCalculator.Calculate(Flanges(100, 90, 200), DimensionMode.Outer, configured).Value.Source = BendSource.Formula,
                "Muul tootjal kasutatakse puuduva rea puhul arvutuslikku hinnangut")
            Expect(PressBrakeMachine.ForceLimit(shop.Name) = 80 AndAlso PressBrakeMachine.LengthLimit(shop.Name).GetValueOrDefault() = 1250 AndAlso
                Not PressBrakeMachine.SupportsSimulation(shop.Name) AndAlso Not BendCalculator.CheckMachine(calculated, configured, 1300).CanBend,
                "Valitud pingi piirid, arvutus ja simulatsioonimudel on eraldi")
            Dim copy = PressSettings.CreateDefault().Find(PressBrakeMachine.Xpert320Name)
            Expect(copy.CopyBySoftRows(data.Material("DC01"), 3) > 0 AndAlso copy.CopyBySoftRows(data.Material("DC01"), 3) = 0 AndAlso
                shop.CopyBySoftRows(data.Material("DC01"), 3) = 0, "BySofti lähteridade koopia on tootjapõhine ja ei tekita duplikaate")
            configured.Machine = PressBrakeMachine.Xpert320Name
            Expect(BendCalculator.Calculate(Flanges(100, 60, 200), DimensionMode.Outer, configured).Value.Source <> BendSource.PressTable,
                "Teine pink ei kasuta sama võtmega tabelirida")
            File.WriteAllText(Path.Combine(localFolder, PressSettings.FileName), "{")
            Dim recovery = PressSettings.PrepareRecovery(localFolder)
            recovery.LoadBackup(thirdBackup)
            Dim damaged = recovery.Save(localFolder)
            Expect(File.ReadAllText(damaged) = "{" AndAlso Near(PressSettings.Load(localFolder).Find(shop.Name).Table.Single().Deduction, 2.85),
                "Varukoopia taastub ka vigase andmefaili korral")
            ' 1.13.32: salvestatud seadistuse sisseehitatud read sünkroniseeritakse lugemisel programmi omadega (kõik nurgad, ka 90°).
            Dim syncFolder = Path.Combine(folder, "press-sync")
            Dim untouched = PressSettings.CreateDefault()
            untouched.Save(syncFolder)
            Dim sameAsBuiltIn = PressSettings.Load(syncFolder)
            Expect(sameAsBuiltIn.BuiltInSyncCount = 0 AndAlso sameAsBuiltIn.BuiltInSyncNote = "", "Muutmata seadistus ei vaja sünkroonimist: " & sameAsBuiltIn.BuiltInSyncNote)
            Dim outdated = PressSettings.Load(syncFolder)
            Dim small = outdated.Find(PressBrakeMachine.Xpert150Name)
            Dim rightAngles = small.Table.Where(Function(r) Near(r.Angle, 90)).Take(3).ToList()
            Dim stale90 = rightAngles(0), edited = rightAngles(1), missing = rightAngles(2)
            Dim builtInValue = stale90.Deduction, missingValue = missing.Deduction, rowCount = small.Table.Count
            stale90.Deduction += 1
            edited.Deduction += 2
            edited.IsCustom = True
            Dim editedValue = edited.Deduction
            small.Table.Remove(missing)
            small.Table.Add(New PressTable.Row With {.Material = "DC01", .Thickness = 77, .DieWidth = 10, .DieRadius = 1, .PunchRadius = 1, .Angle = 90, .Deduction = 1.11, .Kind = "puudub"})
            small.Table.Add(New PressTable.Row With {.Material = "DC01", .Thickness = 78, .DieWidth = 10, .DieRadius = 1, .PunchRadius = 1, .Angle = 90, .Deduction = 2.22, .IsCustom = True})
            small.Table.Add(New PressTable.Row With {.Material = "DC01", .Thickness = 79, .DieWidth = 10, .DieRadius = 1, .PunchRadius = 1, .Angle = 90, .Deduction = 3.33, .Kind = "BySofti lähterida"})
            Dim big = outdated.Find(PressBrakeMachine.Xpert320Name)
            Dim bigStale = big.Table.First()
            Dim bigValue = bigStale.Deduction
            bigStale.Deduction -= 0.5
            outdated.Save(syncFolder)
            Dim synced = PressSettings.Load(syncFolder)
            Dim syncedSmall = synced.Find(PressBrakeMachine.Xpert150Name)
            Dim rowLike = Function(table As List(Of PressTable.Row), source As PressTable.Row) table.Single(Function(r) r.Material = source.Material AndAlso Near(r.Thickness, source.Thickness) AndAlso
                Near(r.DieWidth, source.DieWidth) AndAlso Near(r.DieRadius, source.DieRadius) AndAlso Near(r.PunchRadius, source.PunchRadius) AndAlso Near(r.Angle, source.Angle))
            Expect(synced.BuiltInSyncCount = 4 AndAlso synced.BuiltInSyncNote.Contains("Xpert 150") AndAlso synced.BuiltInSyncNote.Contains("lisatud 1, uuendatud 1, eemaldatud 1") AndAlso
                   synced.BuiltInSyncNote.Contains("Xpert 320") AndAlso synced.BuiltInSyncNote.Contains("lisatud 0, uuendatud 1, eemaldatud 0"), "Sünkroonimise arv ja kirjeldus: " & synced.BuiltInSyncCount.ToString() & " " & synced.BuiltInSyncNote)
            Expect(Near(rowLike(syncedSmall.Table, stale90).Deduction, builtInValue) AndAlso Near(rowLike(syncedSmall.Table, missing).Deduction, missingValue) AndAlso
                   Near(rowLike(synced.Find(PressBrakeMachine.Xpert320Name).Table, bigStale).Deduction, bigValue), "Programmi 90° read saavad sisseehitatud väärtuse ja puuduv rida tuleb tagasi")
            Expect(Near(rowLike(syncedSmall.Table, edited).Deduction, editedValue) AndAlso rowLike(syncedSmall.Table, edited).IsCustom AndAlso
                   Not syncedSmall.Table.Any(Function(r) Near(r.Thickness, 77)) AndAlso syncedSmall.Table.Any(Function(r) Near(r.Thickness, 78) AndAlso Near(r.Deduction, 2.22)) AndAlso
                   syncedSmall.Table.Any(Function(r) Near(r.Thickness, 79) AndAlso Near(r.Deduction, 3.33)) AndAlso syncedSmall.Table.Count = rowCount + 2,
                   "Käsitsi muudetud, käsitsi lisatud ja BySofti lähterida jäävad; programmist eemaldatud rida kaob")
            ' Fail ise ei muutu enne salvestamist: teine lugemine leiab samad erinevused.
            Expect(PressSettings.Load(syncFolder).BuiltInSyncCount = 4, "Sünkroonimine on mälus kuni salvestamiseni")
        Finally
            PressSettings.Active = original
        End Try
    End Sub

    Private Sub BySoftRoundTrip()
        Dim working = Path.Combine(folder, "bysoft-package")
        Dim tableFile = WriteTable(working)
        Dim source = Path.Combine(working, "source.zip")
        Dim copied = Path.Combine(working, "copied.zip")
        Dim exported = Path.Combine(working, "exported.zip")
        Dim machineContents = "<BendingMachine Width=""4100"" />"
        Using archive = ZipFile.Open(source, ZipArchiveMode.Create)
            archive.CreateEntryFromFile(tableFile, "Database/Tables/TEST.bendingmaterialx")
            For Each entry In New (Name As String, Xml As String)() {
                ("Tools/test.lowertoolx", "<LowerTool Name=""Test V16"" OpeningWidth=""16"" OpeningRadius=""2"" />"),
                ("Tools/test.uppertoolx", "<UpperTool Name=""Test P1"" Radius=""1"" />"),
                ("Machine/test.bendingmachinex", machineContents)}
                Using writer As New StreamWriter(archive.CreateEntry(entry.Name).Open())
                    writer.Write(entry.Xml)
                End Using
            Next
        End Using
        Dim data = BySoftPackage.Install(source, working)
        Dim active = Path.Combine(working, BySoftPackage.FileName)
        Expect(BySoftPackage.Export(active, copied, Array.Empty(Of PressTable.Row)()) = 0 AndAlso
            File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(copied)), "Muutmata BySofti ZIP on baidi täpsusega sama")
        Dim machine = PressSettings.CreateDefault().Find(PressBrakeMachine.Xpert320Name)
        machine.CopyBySoftRows(data.Material("TEST"), 3)
        Dim row = machine.Table.First(Function(r) r.Material = "TEST" AndAlso r.Angle = 90 AndAlso r.PunchRadius = 1)
        row.Deduction = 5.1
        row.IsCustom = True
        Expect(BySoftPackage.Export(active, exported, machine.Table) = 1, "BySofti eksport rakendab käsitsi muudetud rea")
        Dim updated = BySoftPackage.Load(exported).Material("TEST").Tables.First(Function(t) t.Thickness = 3 AndAlso t.PunchRadius = 1).
            Entries.Single(Function(entry) entry.Angle = 90)
        Expect(Near(updated.DeltaX, 5.1) AndAlso Near(updated.MValue, 0.9), "Muudetud BySofti fail loetakse tagasi ja MValue järgib mahaarvamist")
        Using archive = ZipFile.OpenRead(exported), reader As New StreamReader(archive.GetEntry("Machine/test.bendingmachinex").Open())
            Expect(archive.Entries.Count = 4 AndAlso reader.ReadToEnd() = machineContents, "Originaalsed failinimed, kaustad ja muud failid säilivad")
        End Using
        Dim inputTree = Path.Combine(working, "input-tree")
        ZipFile.ExtractToDirectory(source, inputTree)
        Directory.CreateDirectory(Path.Combine(inputTree, "Database", "Empty"))
        Dim installFolder = Path.Combine(working, "folder-install")
        BySoftPackage.InstallFolder(inputTree, installFolder)
        Dim folderPackage = Path.Combine(installFolder, BySoftPackage.FileName)
        Dim resultTree = Path.Combine(working, "result-tree")
        Expect(BySoftPackage.ExportFolder(folderPackage, resultTree, Array.Empty(Of PressTable.Row)()) = 0, "Kausta eksport ilma muudatusteta")
        For Each inputFile In Directory.EnumerateFiles(inputTree, "*", SearchOption.AllDirectories)
            Expect(File.ReadAllBytes(inputFile).SequenceEqual(File.ReadAllBytes(Path.Combine(resultTree, Path.GetRelativePath(inputTree, inputFile)))),
                "BySofti kausta eksport säilitab failinime ja sisu")
        Next
        Dim editedTree = Path.Combine(working, "edited-tree")
        Expect(BySoftPackage.ExportFolder(folderPackage, editedTree, machine.Table) = 1 AndAlso
            Directory.Exists(Path.Combine(editedTree, "Database", "Empty")) AndAlso
            File.ReadAllText(Path.Combine(editedTree, "Machine", "test.bendingmachinex")) = machineContents, "Kausta eksport säilitab ka tühjad kaustad ja masinaseaded")
        Dim fromEditedTree = BySoftPackage.InstallFolder(editedTree, installFolder)
        Expect(Near(fromEditedTree.Material("TEST").Tables.First(Function(t) t.Thickness = 3 AndAlso t.PunchRadius = 1).DeltaXAt(90).Value, 5.1) AndAlso
            Directory.GetFiles(Path.Combine(installFolder, PressSettings.BackupFolderName)).Length = 1, "Eksporditud kaust loetakse tagasi ja import varundab eelmise")
        Try
            BySoftPackage.ExportFolder(folderPackage, editedTree, machine.Table)
            Throw New Exception("Kausta eksport kirjutas üle olemasoleva sihtkausta.")
        Catch ex As IOException
            Expect(File.ReadAllText(Path.Combine(editedTree, "Machine", "test.bendingmachinex")) = machineContents, "Olemasolev kaust säilib")
        End Try
        BySoftPackage.Install(exported, working)
        Dim backup = Directory.GetFiles(Path.Combine(working, PressSettings.BackupFolderName)).Single()
        Expect(File.ReadAllBytes(backup).SequenceEqual(File.ReadAllBytes(source)), "BySofti andmebaasi uuendamine varundab eelmise ZIP-i")
        row.Angle = 17
        Try
            BySoftPackage.Export(active, copied, machine.Table)
            Throw New Exception("Puuduva BySofti reaga eksport läks läbi.")
        Catch ex As InvalidDataException
            Expect(File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(copied)), "Ebaõnnestunud eksport jätab sihtfaili terveks")
        End Try
    End Sub

    Private Sub EmbeddedData()
        Dim data = BystronicData.LoadEmbedded()
        Expect(data.Problems.Count = 0, "Sisse ehitatud andmete vead: " & String.Join("; ", data.Problems))
        Expect(data.Materials.Count = 14 AndAlso data.Dies.Count >= 25 AndAlso data.Punches.Count >= 15, $"Andmed: {data.Materials.Count} materjali, {data.Dies.Count} matriitsi, {data.Punches.Count} templit")
        Expect(data.Dies.Any(Function(d) Near(d.OpeningWidth, 32) AndAlso Near(d.OpeningRadius, 4)), "V32 r4 matriits puudub")
        ' Operaatorite käsitsi kirjutatud mahaarvamised (tabeli väärtus, ka lähima matriitsi korral).
        For Each c In New(Material As String, T As Double, V As Double, Rd As Double, Rp As Double, Bd As Double)() {
                ("DC01", 3, 16, 2, 1, 4.85), ("S355MC", 6, 32, 4, 3, 10.21), ("S355MC", 5, 32, 4, 3, 9.06), ("1.4401", 5, 32, 4, 1, 9.28), ("DC01", 1, 10, 0.5, 1, 2.21), ("1.4301", 1, 6, 0.75, 1, 1.96)}
            Dim s = Setup(data, c.Material, c.T, c.V, c.Rd, c.Rp)
            Dim r = BendCalculator.Calculate(New Double() {100, 200}, DimensionMode.Outer, s)
            Expect((r.Value.Source = BendSource.TableExact OrElse r.Value.Source = BendSource.TableNearTool) AndAlso Near(r.Value.Deduction, c.Bd), $"{c.Material} t{c.T} V{c.V}: oodati {c.Bd}, sai {r.Value.Deduction} ({r.Value.Source})")
            Expect(Near(r.FlatLength, 300 - c.Bd), "Pinnalaotus 100+200")
        Next
        Dim nearDieSetup = Setup(data, "DD11", 1.5, 10, 0.5, 1)
        Dim nearDie = BendCalculator.Calculate(New Double() {100, 200}, DimensionMode.Outer, nearDieSetup)
        Expect(nearDie.Value.Source = BendSource.TableNearTool AndAlso Near(nearDie.Value.Deduction, 2.78) AndAlso
            nearDie.Warnings.Any(Function(w) w.Contains("õlaraadius tabelis r1")), "Teise õlaraadiusega tabelirida on lähend.")
        ' Sisemõõdud: DC01 3 mm V16, sise 20 + 40 → välis 23 + 43 = 66 − 4,85 = 61,15.
        Dim inner = BendCalculator.Calculate(New Double() {20, 40}, DimensionMode.Inner, Setup(data, "DC01", 3, 16, 2, 1))
        Expect(Near(inner.FlatLength, 61.15), "Sisemõõdud: " & inner.FlatLength)
        ' U-profiil S355MC 5 mm V32 r3: 60 + 100 + 60 − 2 × 9,06 = 201,88; painde jooned 55,47 ja 146,41.
        Dim u = BendCalculator.Calculate(New Double() {60, 100, 60}, DimensionMode.Outer, Setup(data, "S355MC", 5, 32, 4, 3))
        Expect(Near(u.FlatLength, 201.88) AndAlso u.BendLines.Length = 2 AndAlso Near(u.BendLines(0), 55.47) AndAlso Near(u.BendLines(1), 146.41), $"U-profiil: {u.FlatLength} / {String.Join(",", u.BendLines)}")
        ' Kasutaja kaust ilma failideta → sisse ehitatud andmed.
        Expect(BystronicData.LoadDefault(Path.Combine(folder, "tühi")).Materials.Count = 14, "Tühi kasutaja kaust peab andma sisse ehitatud andmed")
        ' Üks kasutaja tööriist asendab sama nimega tööriista, ülejäänud tööriistad ja materjalid säilivad.
        Dim userFolder = Path.Combine(folder, "osaline eksport")
        Dim exportFolder = Path.Combine(userFolder, BystronicData.FolderName)
        Directory.CreateDirectory(exportFolder)
        Dim originalDie = data.Dies(0)
        Dim customDie As New Xml.Linq.XElement("LowerTool", New Xml.Linq.XAttribute("Name", originalDie.Name.Trim().ToLowerInvariant()),
            New Xml.Linq.XAttribute("OpeningWidth", originalDie.OpeningWidth), New Xml.Linq.XAttribute("OpeningRadius", 0.123))
        customDie.Save(Path.Combine(exportFolder, "matriits.lowertoolx"))
        File.WriteAllText(Path.Combine(exportFolder, "vigane.bendingmaterialx"), "<")
        Dim combined = BystronicData.LoadDefault(userFolder)
        Expect(combined.Dies.Count = data.Dies.Count AndAlso combined.Punches.Count = data.Punches.Count AndAlso combined.Materials.Count = data.Materials.Count,
            "Osaline eksport peab säilitama puuduvad tööriistad ja materjalid")
        Expect(Near(combined.Dies.Single(Function(d) String.Equals(d.Name.Trim(), originalDie.Name.Trim(), StringComparison.OrdinalIgnoreCase)).OpeningRadius, 0.123) AndAlso
            combined.Problems.Any(Function(p) p.Contains("vigane.bendingmaterialx")), "Kasutaja tööriista ülekirjutus ja vigase faili teade")
        Dim customMaterial As New Xml.Linq.XElement("BendingMaterial", New Xml.Linq.XAttribute("Name", "DC01"),
            New Xml.Linq.XAttribute("TensileStrength", 444), New Xml.Linq.XElement("BendingMaterialTable",
                New Xml.Linq.XAttribute("SheetThickness", 2), New Xml.Linq.XAttribute("DieOpeningWidth", 16),
                New Xml.Linq.XAttribute("DieOpeningRadius", 2), New Xml.Linq.XAttribute("PunchRadius", 1),
                New Xml.Linq.XElement("BendingMaterialTableEntry", New Xml.Linq.XAttribute("BendAngle", 90), New Xml.Linq.XAttribute("DeltaX", 3.21))))
        customMaterial.Save(Path.Combine(exportFolder, "materjal.bendingmaterialx"))
        Dim overridden = BystronicData.LoadDefault(userFolder)
        Expect(overridden.Materials.Count = data.Materials.Count AndAlso overridden.Material("DC01").Tables.Count = 1 AndAlso
            Near(overridden.Material("DC01").TensileStrength, 444) AndAlso overridden.Material("S355MC") IsNot Nothing,
            "Kasutaja tabel asendab sama materjali andmed ja säilitab muud materjalid")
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
        Expect(data.Material("TEST") IsNot Nothing AndAlso data.Material("TEST").Tables.Count = 3 AndAlso data.Material("S355MC") IsNot Nothing,
            "Kasutaja kausta uus materjal peab lisanduma sisse ehitatud materjalidele")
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
        ' 1.13.32: lähedased paksused (2↔3) ja sama matriitsiraadius ei anna lisahoiatust; lai vahe (üle 2×) ja eri matriitsiraadius annavad,
        ' väärtus jääb samaks sirgjooneliseks interpolatsiooniks.
        Expect(Not mid.Warnings.Any(Function(w) w.Contains("paksusevahe") OrElse w.Contains("eri matriitsiraadius")), "Interpoleerimine: lisahoiatust ei tohi olla: " & String.Join("|", mid.Warnings))
        Dim sparse As New BendMaterial With {.Name = "PROOV-HÕRE", .TensileStrength = 400}
        For Each row In {(1.0, 2.0, 2.0), (3.0, 4.0, 5.0)}
            Dim tableSet As New BendTableSet With {.Thickness = row.Item1, .DieWidth = 16, .DieRadius = row.Item2, .PunchRadius = 1}
            tableSet.Entries.Add(New BendTableEntry With {.Angle = 90, .DeltaX = row.Item3, .MValue = 1})
            tableSet.Entries.Add(New BendTableEntry With {.Angle = 120, .DeltaX = 1.5, .MValue = 1})
            sparse.Tables.Add(tableSet)
        Next
        Dim wideGap = BendCalculator.Calculate(New Double() {50, 50}, DimensionMode.Outer, New BendSetup With {.Material = sparse, .Thickness = 2,
            .Die = New DieTool With {.Name = "V16", .OpeningWidth = 16, .OpeningRadius = 2}, .Punch = New PunchTool With {.Name = "P r1", .Radius = 1}})
        Expect(wideGap.Value.Source = BendSource.TableInterpolated AndAlso Near(wideGap.Value.Deduction, 3.5) AndAlso wideGap.Warnings.Any(Function(w) w.Contains("paksusevahe on lai")) AndAlso
               wideGap.Warnings.Any(Function(w) w.Contains("eri matriitsiraadius")), "Interpoleerimine laia vahega: " & wideGap.Value.Deduction.ToString() & " " & String.Join("|", wideGap.Warnings))
        ' Väljaspool tabelit: t4 → valem + hoiatus, ei ekstrapoleerita.
        Dim outside = BendCalculator.Calculate(New Double() {80, 80}, DimensionMode.Outer, Setup(data, "TEST", 4, 16, 2, 1))
        Expect(outside.Value.Source = BendSource.Formula AndAlso Near(outside.Value.Deduction, BendCalculator.FormulaDeduction("TEST", 4, 16, 1)) AndAlso outside.Warnings.Any(Function(w) w.Contains("ei ekstrapoleerita")), "Valem: " & outside.Value.Deduction)
        ' Valem materjalipere järgi (ri = max(c·V, templi raadius)): pehme teras t2 V16 → 3,879; alumiinium 3,699; S355 t6 V32 r3 → 10,333.
        Expect(Near(BendCalculator.FormulaDeduction("DC01", 2, 16, 1), 3.879, 0.002), "Valem DC01 " & BendCalculator.FormulaDeduction("DC01", 2, 16, 1))
        Expect(Near(BendCalculator.FormulaDeduction("AW5754", 2, 16, 1), 3.699, 0.002) AndAlso Near(BendCalculator.FormulaDeduction("S355MC", 6, 32, 3), 10.333, 0.002) AndAlso Near(BendCalculator.FormulaDeduction("1.4301", 2, 16, 1), 4.137, 0.002), "Valem Al/S355/RV")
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
        VerifiedBends.Append(csv, New VerifiedRecord With {.Date = New DateTime(2026, 11, 20), .Material = "TEST", .Thickness = 2, .DieWidth = 16, .DieRadius = 2, .PunchRadius = 1, .DieName = s.Die.Name, .PunchName = s.Punch.Name, .Mode = DimensionMode.Outer, .Segments = New Double() {50, 100, 50}, .FlatLength = 193.2, .Who = "Mati", .Note = "sobis; proovitud"})
        Dim verified = VerifiedBends.Load(csv)
        Expect(verified.Problems.Count = 0 AndAlso verified.Records.Count = 1 AndAlso verified.Records(0).Note = "sobis; proovitud", "CSV lugemine")
        Dim same = BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, s, verified)
        Expect(same.Value.Source = BendSource.VerifiedPart AndAlso Near(same.FlatLength, 193.2) AndAlso Near(same.TableValue.Deduction, 3.6), "Kinnitatud detail: " & same.FlatLength)
        Dim nearSize = BendCalculator.Calculate(New Double() {50.25, 100, 50}, DimensionMode.Outer, s, verified)
        Expect(Near(nearSize.FlatLength, 193.45) AndAlso Near(nearSize.Value.Deduction, 3.4), "Lähedane mõõt peab kasutama kinnituse mahaarvamist")
        Dim alternateTool = Setup(data, "TEST", 2, 16, 2, 1)
        alternateTool.Punch.Name = "Teine sama raadiusega tempel"
        Expect(BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, alternateTool, verified).Value.Source = BendSource.TableExact,
            "Nimega kinnitus ei või üle kanduda teisele templile")
        ' Teine detail: kinnituste mediaan 3,4 → 40/80/40: 160 − 6,8 = 153,2.
        Dim other = BendCalculator.Calculate(New Double() {40, 80, 40}, DimensionMode.Outer, s, verified)
        Expect(other.Value.Source = BendSource.VerifiedRecords AndAlso Near(other.FlatLength, 153.2), "Kinnituste mahaarvamine: " & other.FlatLength)
        ' Teine kinnitus 3,8 → mediaan 3,6, vahemik > 0,3 → hoiatus.
        VerifiedBends.Append(csv, New VerifiedRecord With {.Date = New DateTime(2026, 11, 21), .Material = "TEST", .Thickness = 2, .DieWidth = 16, .DieRadius = 2, .PunchRadius = 1, .DieName = s.Die.Name, .PunchName = s.Punch.Name, .Mode = DimensionMode.Outer, .Segments = New Double() {60, 60}, .FlatLength = 116.2})
        verified = VerifiedBends.Load(csv)
        Dim spread = BendCalculator.Calculate(New Double() {40, 80, 40}, DimensionMode.Outer, s, verified)
        Expect(Near(spread.Value.Deduction, 3.6) AndAlso spread.Warnings.Any(Function(w) w.Contains("erinevad")), "Kinnituste vahemiku hoiatus")
        ' Teise paksuse kinnitus ei mõjuta.
        Dim t3 = BendCalculator.Calculate(New Double() {50, 50}, DimensionMode.Outer, Setup(data, "TEST", 3, 16, 2, 1), verified)
        Expect(t3.Value.Source = BendSource.TableExact, "Teise paksuse kinnitus ei tohi mõjuda")
        ' Pingi kinnitus: kehtib ainult samale pingile; pingita (vanad) read kehtivad kõigile.
        Dim machineCsv = Path.Combine(folder, "kinnitused-pink", VerifiedBends.FileName)
        Dim onMachine As New VerifiedRecord With {.Date = New DateTime(2026, 11, 30), .Material = "TEST", .Thickness = 2, .DieWidth = 16, .DieRadius = 2, .PunchRadius = 1, .Mode = DimensionMode.Outer, .Segments = New Double() {50, 100, 50}, .FlatLength = 192, .Machine = "Xpert 320"}
        VerifiedBends.Append(machineCsv, onMachine)
        Expect(VerifiedBends.FormatLine(onMachine).EndsWith(";Xpert 320") AndAlso VerifiedBends.Header.EndsWith(";pink"), "Pingi veerg: " & VerifiedBends.FormatLine(onMachine))
        Dim perMachine = VerifiedBends.Load(machineCsv)
        Expect(perMachine.Problems.Count = 0 AndAlso perMachine.Records(0).Machine = "Xpert 320", "Pingi veeru lugemine")
        Dim s320 = Setup(data, "TEST", 2, 16, 2, 1) : s320.Machine = "Xpert 320"
        Dim s150 = Setup(data, "TEST", 2, 16, 2, 1) : s150.Machine = "Xpert 150"
        Expect(BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, s320, perMachine).Value.Source = BendSource.VerifiedPart, "Sama pingi kinnitus peab kehtima")
        Expect(BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, s150, perMachine).Value.Source = BendSource.TableExact, "Teise pingi kinnitus ei tohi mõjuda")
        Expect(BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, s, perMachine).Value.Source = BendSource.TableExact, "Pingita seadistusele ei kehti pingi kinnitus")
        Expect(BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, s150, verified).Value.Source = BendSource.VerifiedPart, "Pingita kinnitus kehtib igale pingile")
        perMachine.Records.AddRange(verified.Records)
        Expect(Near(BendCalculator.Calculate(New Double() {40, 80, 40}, DimensionMode.Outer, s320, perMachine).Value.Deduction, 4),
            "Pingi olemasolev kinnitus peab olema tähtsam pingita kirjetest")
        ' Sama kuupäeva uus sisestus peab asendama sama detaili varasema mõõtmise.
        Dim corrected = VerifiedBends.Load(machineCsv).Records.Single()
        corrected.FlatLength = 192.25
        perMachine.Records.Add(corrected)
        Expect(Near(BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, s320, perMachine).FlatLength, 192.25),
            "Samal päeval lisatud parandus peab jõudma pinnalaotusse")
        WorkshopMeasurementImport(s320, s150)
    End Sub

    Private Sub WorkshopMeasurementImport(selected As BendSetup, anotherMachine As BendSetup)
        Dim importFolder = Path.Combine(folder, "operaatori-import")
        Directory.CreateDirectory(importFolder)
        Dim source = Path.Combine(importFolder, "operaatori-pl.csv")
        File.WriteAllLines(source, {WorkshopMeasurements.Header,
            "TEST;2;V16;" & selected.Punch.Name & ";;70|85;45;153,20;üks paine",
            "TEST;2;V16;" & selected.Punch.Name & ";Xpert 150;80|95;90;170,1;teine pink",
            "TEST;2;V16;" & selected.Punch.Name & ";;70|80;90;180;vigane PL"})
        Dim incoming As New WorkshopMeasurements(source, selected, New DateTime(2026, 12, 4))
        Expect(incoming.Records.Count = 1 AndAlso incoming.OtherSetups = 1 AndAlso incoming.Problems.Count = 1,
            "Operaatori CSV peab tuvastama õige seadistuse ja vigase rea")
        Expect(WorkshopMeasurements.FromText(File.ReadAllText(source), selected, New DateTime(2026, 12, 4)).Records.Count = 1,
            "Lõikelaualt peab saama importida sama CSV-i")
        Dim confirmation = incoming.Records.Single()
        Expect(confirmation.Machine = selected.Machine AndAlso confirmation.DieName = selected.Die.Name AndAlso Near(confirmation.FlatLength, 153.2),
            "Imporditud mõõt peab kasutama valitud pingi ja tööriista täpseid andmeid")
        confirmation.DieName &= "  "
        Dim target = Path.Combine(importFolder, VerifiedBends.FileName)
        VerifiedBends.Append(target, New VerifiedRecord With {.Date = New DateTime(2026, 12, 4), .Material = "TEST",
            .Thickness = selected.Thickness, .DieName = selected.Die.Name, .DieWidth = selected.Die.OpeningWidth, .DieRadius = selected.Die.OpeningRadius,
            .PunchName = selected.Punch.Name, .PunchRadius = selected.Punch.Radius, .Machine = selected.Machine,
            .Segments = {80.0, 100.0}, .FlatLength = 176})
        Dim previous = File.ReadAllBytes(target)
        Expect(VerifiedBends.ImportMeasurements(target, incoming.Records) = 1 AndAlso
            VerifiedBends.ImportMeasurements(target, incoming.Records) = 0, "Impordi kordamine ei tohi kinnitust duplitseerida")
        Expect(File.ReadAllBytes(Directory.GetFiles(Path.Combine(importFolder, "varukoopiad")).Single()).SequenceEqual(previous),
            "Kinnituste import peab säilitama varasema faili byte-täpselt")
        Dim imported = VerifiedBends.Load(target)
        Expect(imported.Records.Count = 2 AndAlso imported.Problems.Count = 0, "Varasemad ja uued PL-id peavad pärast importi alles olema")
        Expect(Near(BendCalculator.Calculate(Flanges(40, 45, 50), DimensionMode.Outer, selected, imported).FlatLength, 88.2),
            "Mõõdetud 45° mahaarvamine peab rakenduma ka teisele detailile")
        Expect(BendCalculator.Calculate(Flanges(40, 45, 50), DimensionMode.Outer, anotherMachine, imported).Value.Source <> BendSource.VerifiedRecords,
            "Imporditud PL ei tohi kanduda teisele pingile")
        WorkshopAcuteMeasurement(selected)
    End Sub

    ' Operaatori import, teravnurk: välismõõt on vaikimisi puutujani (operaator ei saa virtuaalse teravnurgani mõõta) ja teisendatakse
    ' + (ri + t)(tan(β/2) − 1) mõlemale naaberäärele; veerg teravnurga_moot = teravnurk jätab mõõdud alles. Kuupäeva veerg, nurga lubatud viga 0,5°.
    Private Sub WorkshopAcuteMeasurement(selected As BendSetup)
        Dim header = WorkshopMeasurements.Header & ";" & WorkshopMeasurements.AcuteColumn & ";" & WorkshopMeasurements.DateColumn
        Dim punch = selected.Punch.Name
        Dim text = String.Join(ChrW(10), {header,
            "TEST;2;V16;" & punch & ";;60|70;135;120;terav puutujani;;2026-11-20",
            "TEST;2;V16;" & punch & ";;60|70;135;120;terav teravnurgani;teravnurk;",
            "TEST;2;V16;" & punch & ";;60|70;-135;120;alla, vaikimisi puutuja",
            "TEST;2;V16;" & punch & ";;60|70;45;125;nüri;puutuja;20.11.2026",
            "TEST;2;V16;" & punch & ";;60|70;135;120;vale;kuskile;",
            "TEST;2;V16;" & punch & ";;60|70;135;120;vale kuupäev;;31.31.2026"})
        Dim today = New DateTime(2026, 12, 6)
        Dim incoming = WorkshopMeasurements.FromText(text, selected, today)
        Expect(incoming.Records.Count = 4 AndAlso incoming.Problems.Count = 2 AndAlso incoming.Problems.Any(Function(p) p.Contains(WorkshopMeasurements.AcuteColumn)) AndAlso
            incoming.Problems.Any(Function(p) p.Contains("kuupäev")), "Teravnurga veerg: " & incoming.Records.Count & " / " & String.Join(" | ", incoming.Problems))
        ' Oodatav lisand programmi siseraadiusega.
        Dim radius = BendCalculator.Calculate(Flanges(60, 135, 70), DimensionMode.Outer, selected).BendRadii(0)
        Dim perFlange = (radius + selected.Thickness) * (Math.Tan(135 * Math.PI / 360) - 1)
        Expect(perFlange > 1, "Teravnurga lisand peab olema positiivne: " & perFlange)
        Dim tangent = incoming.Records(0), sharp = incoming.Records(1), down = incoming.Records(2), obtuse = incoming.Records(3)
        Expect(Near(tangent.Segments(0), 60 + perFlange) AndAlso Near(tangent.Segments(1), 70 + perFlange) AndAlso tangent.Note.Contains("puutujast teravnurgani") AndAlso
            Near(tangent.Deduction(), 130 + 2 * perFlange - 120), "Puutujani mõõdetud teravnurk teisendatud: " & String.Join("|", tangent.Segments))
        Expect(Near(sharp.Segments(0), 60) AndAlso Near(sharp.Segments(1), 70) AndAlso Not sharp.Note.Contains("puutujast"), "Teravnurgani mõõdetud jääb muutmata")
        Expect(Near(down.Segments(0), 60 + perFlange), "Alla painutatud teravnurk (−135°) teisendatakse samuti")
        Expect(Near(obtuse.Segments(0), 60) AndAlso Near(obtuse.Segments(1), 70), "Nürinurk (45°) ei muutu")
        ' Kuupäev: veerust, muidu impordi kuupäev.
        Expect(tangent.Date = New DateTime(2026, 11, 20) AndAlso sharp.Date = today AndAlso obtuse.Date = New DateTime(2026, 11, 20), "Mõõtmise kuupäev: " & tangent.Date.ToString("yyyy-MM-dd"))
        ' Vana päis (9 veergu) töötab edasi; teravnurk vaikimisi puutujani. Vaikimisi saab muuta (nt kasutajaliidesest).
        Dim oldText = String.Join(ChrW(10), {WorkshopMeasurements.Header, "TEST;2;V16;" & punch & ";;60|70;135;120;vana päis"})
        Expect(Near(WorkshopMeasurements.FromText(oldText, selected, today).Records.Single().Segments(0), 60 + perFlange), "Vana päis: vaikimisi puutuja")
        Expect(Near(WorkshopMeasurements.FromText(oldText, selected, today, AcuteMeasure.Sharp).Records.Single().Segments(0), 60), "Vaikimisi teravnurk")
        Try
            WorkshopMeasurements.FromText(WorkshopMeasurements.Header & ";muu" & ChrW(10), selected, today)
            Throw New Exception("Tundmatu veerg päises peab olema viga")
        Catch ex As InvalidDataException
        End Try
        ' Teisendatud kinnitus annab programmis sama pinnalaotuse sama (teravnurgani mõõdetud) detaili jaoks.
        Dim verified As New VerifiedBends
        verified.Records.Add(tangent)
        Dim sameNoDate = BendCalculator.Calculate(Flanges(60 + perFlange, 135, 70 + perFlange), DimensionMode.Outer, selected, verified)
        Expect(sameNoDate.Value.Source = BendSource.VerifiedPart AndAlso Near(sameNoDate.FlatLength, 120), "Teisendatud kinnitus vastab teravnurgani detailile: " & sameNoDate.FlatLength)
        ' Nurga lubatud viga 0,5°: 135,4° detail kasutab 135° kinnituse mahaarvamist, 136° mitte.
        Dim other = BendCalculator.Calculate(Flanges(50, 135.4, 50), DimensionMode.Outer, selected, verified)
        Expect(other.Bends(0).Source = BendSource.VerifiedRecords AndAlso Near(other.Bends(0).Deduction, tangent.Deduction()), "135,4° kasutab 135° kinnitust: " & other.Bends(0).Source.ToString())
        Expect(BendCalculator.Calculate(Flanges(50, 136, 50), DimensionMode.Outer, selected, verified).Bends(0).Source <> BendSource.VerifiedRecords, "136° ei kasuta 135° kinnitust")
        Expect(verified.DerivedDeduction(selected, 134.6) IsNot Nothing AndAlso verified.DerivedDeduction(selected, 134.4) Is Nothing, "Nurga lubatud viga on 0,5°")
    End Sub

    Private Function Flanges(ParamArray values As Double()) As List(Of BendFlange)
        ' Paarid: pikkus, nurk (miinus = alla); viimane arv on viimase ääre pikkus.
        Dim list As New List(Of BendFlange)
        For i = 0 To values.Length - 1 Step 2
            If i = values.Length - 1 Then
                list.Add(New BendFlange With {.Length = values(i)})
            Else
                list.Add(New BendFlange With {.Length = values(i), .BendAngle = Math.Abs(values(i + 1)), .Up = values(i + 1) > 0})
            End If
        Next
        Return list
    End Function

    ' Muud nurgad kui 90° (paindenurk sirgest; tabeli rida = 180 − nurk), ettevõtte tabelitega.
    Private Sub Angles()
        Dim data = BystronicData.LoadEmbedded()
        Dim dc = Setup(data, "DC01", 3, 16, 2, 1)
        ' Tabeli read: paine 60° (sisenurk 120) 2,42; 30° 0,96; 120° 9,97; 135° 15,67.
        For Each c In New(Angle As Double, Bd As Double)() {(60, 2.42), (30, 0.96), (120, 9.97), (135, 15.67)}
            Dim r = BendCalculator.Calculate(Flanges(100, c.Angle, 200), DimensionMode.Outer, dc)
            Expect(r.Bends(0).Source = BendSource.TableExact AndAlso Near(r.Bends(0).Deduction, c.Bd) AndAlso Near(r.FlatLength, 300 - c.Bd), $"DC01 paine {c.Angle}°: {r.Bends(0).Deduction} ({r.Bends(0).Source})")
        Next
        ' Ridade vahel (k interpoleeritud): paine 85° 4,327; 45° 1,609; 105° 6,825.
        For Each c In New(Angle As Double, Bd As Double)() {(85, 4.327), (45, 1.609), (105, 6.825)}
            Dim r = BendCalculator.Calculate(Flanges(100, c.Angle, 200), DimensionMode.Outer, dc)
            Expect(r.Bends(0).Source = BendSource.GeometricModel AndAlso Near(r.Bends(0).Deduction, c.Bd, 0.006), $"DC01 paine {c.Angle}° ridade vahelt: {r.Bends(0).Deduction}")
        Next
        ' Kaks eri nurgaga painet: 50 / 100 / 50, 90° ja 60° → 192,73; painde jooned 47,575 ja 143,94.
        Dim mixed = BendCalculator.Calculate(Flanges(50, 90, 100, -60, 50), DimensionMode.Outer, dc)
        Expect(Near(mixed.FlatLength, 192.73) AndAlso Near(mixed.BendLines(0), 47.575) AndAlso Near(mixed.BendLines(1), 143.94) AndAlso Not mixed.Ups(1), $"Segaprofiil: {mixed.FlatLength} / {String.Join(";", mixed.BendLines)}")
        ' Sisemõõdud suvalise nurgaga: t3, paine 60° lisab 1,732, 120° 5,196, 90° 3.
        Dim outer = BendCalculator.ToOuter(New Double() {100, 100, 100, 100}, DimensionMode.Inner, 3, New Double() {60, 120, 90})
        Expect(Near(outer(0), 101.732) AndAlso Near(outer(1), 106.928) AndAlso Near(outer(2), 108.196) AndAlso Near(outer(3), 103), "Sisemõõdud nurgaga: " & String.Join(";", outer))
        ' S355MC: teravnurga read on mõõdetud puutujani → ümber arvutatud teravnurgani + hoiatus. t5 V32 r3: paine 120° → 19,267; 105° → 12,389; 80° → 7,292.
        Dim s355 = Setup(data, "S355MC", 5, 32, 4, 3)
        Expect(BendCalculator.AcuteConvention(s355.Material.Tables.First(Function(x) Near(x.Thickness, 5) AndAlso Near(x.DieWidth, 32) AndAlso Near(x.DieRadius, 4) AndAlso Near(x.PunchRadius, 3))) = 2, "S355MC t5 V32 r3 teravnurga read: puutujani")
        Dim acute = BendCalculator.Calculate(Flanges(100, 120, 200), DimensionMode.Outer, s355)
        Expect(Near(acute.Bends(0).Deduction, 19.267, 0.006) AndAlso acute.Warnings.Any(Function(w) w.Contains("puutujani")), "S355MC paine 120°: " & acute.Bends(0).Deduction)
        Expect(Near(BendCalculator.Calculate(Flanges(100, 105, 200), DimensionMode.Outer, s355).Bends(0).Deduction, 12.389, 0.006), "S355MC paine 105°")
        Expect(Near(BendCalculator.Calculate(Flanges(100, 80, 200), DimensionMode.Outer, s355).Bends(0).Deduction, 7.292, 0.006), "S355MC paine 80°")
        Expect(BendCalculator.AcuteConvention(dc.Material.Tables.First(Function(x) Near(x.Thickness, 3) AndAlso Near(x.DieWidth, 16))) = 1, "DC01 teravnurga read: teravnurgani")
        ' Templi raadius üle loomuliku: S235 t3 V32 tabel r3 (6,71), c = 0,11 → tabeli siseraadius max(3,52; 3) = 3,52, k = 0,170;
        ' valitud r8 → 2·(8 + 3) − π/2·(8 + 0,170·3) = 8,633; valitud r1 → tabeli r1 rida.
        Dim big = BendCalculator.Calculate(New Double() {100, 100}, DimensionMode.Outer, Setup(data, "S235", 3, 32, 4, 8))
        Expect(Near(big.Value.Deduction, 8.633, 0.006) AndAlso big.Warnings.Any(Function(w) w.Contains("templi raadiuse järgi")) AndAlso Near(big.InnerRadius, 8), "Suur templi raadius: " & big.Value.Deduction)
        ' Paks leht ja tabeli omast suurem templi raadius (S355MC 6 mm V32, tabelis r1 ja r3, valitud r5): hoiatus pingiproovi kohta.
        Dim r5 = BendCalculator.Calculate(New Double() {100, 100}, DimensionMode.Outer, Setup(data, "S355MC", 6, 32, 4, 5))
        Expect(r5.Value.Source = BendSource.TableNearTool AndAlso r5.Warnings.Any(Function(w) w.Contains("Xpert 320 proov")), "Suur templi raadius paksul lehel: " & String.Join("|", r5.Warnings))
        Expect(Not BendCalculator.Calculate(New Double() {100, 100}, DimensionMode.Outer, Setup(data, "S355MC", 6, 32, 4, 1)).Warnings.Any(Function(w) w.Contains("Xpert 320 proov")), "Tabeli templiga hoiatust ei ole")
        ' Lühim äär nurga järgi: V16, paine 120° → 16,0; 15 mm äär annab hoiatuse, 90° juures (11,3) ei anna.
        Expect(BendCalculator.Calculate(Flanges(15, 120, 200), DimensionMode.Outer, dc).Warnings.Any(Function(w) w.Contains("liiga lühike")), "Lühike äär 120° painde juures")
        Expect(Not BendCalculator.Calculate(Flanges(15, 90, 200), DimensionMode.Outer, dc).Warnings.Any(Function(w) w.Contains("liiga lühike")), "15 mm äär 90° juures on piisav")
        ' Jõud nagu BySoft (0,1631·Rm·t²/V): S355 (Rm 550) t5 V32 → 70,1 t/m; t10 V50 → 179,4 t/m (tööriist lubab 180).
        Expect(Near(acute.TonsPerMetre, 70.1, 0.1), "Jõud t5 V32: " & acute.TonsPerMetre)
        Dim heavy = BendCalculator.Calculate(New Double() {50, 100, 50}, DimensionMode.Outer, New BendSetup With {.Material = data.Material("S355MC"), .Thickness = 10, .Die = data.Dies.First(Function(d) d.Name.Trim() = "V50-60"), .Punch = data.Punches.First(Function(p) p.Name.StartsWith("P12SR-110-R10"))})
        Expect(Near(heavy.TonsPerMetre, 179.4, 0.1) AndAlso Near(heavy.FlatLength, 159.2, 0.01), $"10 mm V50 R10: {heavy.FlatLength} / {heavy.TonsPerMetre}")
        Dim limitedSetup As New BendSetup With {.Material = data.Material("S355MC"), .Thickness = 5, .Die = data.Dies.First(Function(d) d.Name = "V32-85"), .Punch = data.Punches.First(Function(p) p.Name.StartsWith("P07R"))}
        Dim limitedResult = BendCalculator.Calculate(Flanges(100, 120, 200), DimensionMode.Outer, limitedSetup)
        ' Pink 320 t × 4100 mm: 10 mm S355 V50 — 1000 mm paine 179 t mahub; 2000 mm vajab 359 t → puudu 39 t, V ≥ 57; 4200 mm on liiga pikk.
        Dim heavySetup As New BendSetup With {.Material = data.Material("S355MC"), .Thickness = 10, .Die = data.Dies.First(Function(d) d.Name.Trim() = "V50-60"), .Punch = data.Punches.First(Function(p) p.Name.StartsWith("P12SR-110-R10"))}
        Dim fits = BendCalculator.CheckMachine(heavy, heavySetup, 1000)
        ' Pingi jõust piisab (179 t), aga tempel P12SR lubab Bystronicu andmetes 160 t/m → punane; V80-ga (112 t/m) on lubatud.
        Expect(Not fits.CanBend AndAlso Near(fits.RequiredTons, 179.4, 0.1) AndAlso fits.Problems.Count = 1 AndAlso fits.Problems(0).Contains("Bystronicu andmed ei luba") AndAlso fits.Problems(0).Contains("tempel P12SR"), "1000 mm V50: " & String.Join(" | ", fits.Problems))
        Dim wideSetup As New BendSetup With {.Material = data.Material("S355MC"), .Thickness = 10, .Die = data.Dies.First(Function(d) d.Name.Trim() = "V80-80"), .Punch = heavySetup.Punch}
        Dim wide = BendCalculator.CheckMachine(BendCalculator.Calculate(New Double() {80, 150, 80}, DimensionMode.Outer, wideSetup), wideSetup, 1000)
        Expect(wide.CanBend AndAlso Near(wide.RequiredTons, 112.1, 0.1) AndAlso wide.Problems.Count = 0, "1000 mm V80 on lubatud: " & wide.Summary)
        Dim wideResult = BendCalculator.Calculate(New Double() {80, 150, 80}, DimensionMode.Outer, wideSetup)
        Expect(BendCalculator.CheckMachine(wideResult, wideSetup, 1500).CanBend, "1500 mm V80 mahub Xpert 320 jõupiiri")
        wideSetup.Machine = PressBrakeMachine.Xpert150Name
        ' Xpert 150 vaikeprofiil: 150 t × 3100 mm (pingi arvuti MachineDataSet.xml) → jõud ja pikkus on mõlemad kontrollitud.
        Dim check150 = BendCalculator.CheckMachine(wideResult, wideSetup, 1000)
        Expect(check150.CanBend AndAlso check150.IsComplete AndAlso check150.Summary.Contains("/ 150 t") AndAlso check150.Summary.Contains("/ 3100 mm") AndAlso Not check150.Summary.Contains("4100"), "Xpert 150 kontroll: " & check150.Summary)
        Expect(BendProtocol.Cells(BendProtocol.Rows(wideResult, wideSetup, 1000)(0)).Last() = "jah", "Xpert 150 protokoll: pingi kontroll täielik")
        Dim tooLong150 = BendCalculator.CheckMachine(wideResult, wideSetup, 1000, 3200)
        Expect(Not tooLong150.CanBend AndAlso tooLong150.Problems.Any(Function(p) p.Contains("tööpikkus 3100 mm")), "Xpert 150 pikkusepiir 3100 mm: " & tooLong150.Summary)
        wideSetup.Machine = PressBrakeMachine.Xpert320Name
        Expect(BendCalculator.CheckMachine(wideResult, wideSetup, 1000, 3200).Problems.All(Function(p) Not p.Contains("tööpikkus")), "Xpert 320-le mahub 3200 mm")
        wideSetup.Machine = PressBrakeMachine.Xpert150Name
        Dim overloaded150 = BendCalculator.CheckMachine(wideResult, wideSetup, 1500)
        Expect(Not overloaded150.CanBend AndAlso overloaded150.Problems.Any(Function(p) p.Contains("pingil on 150 t")), "Xpert 150 jõupiir: " & overloaded150.Summary)
        Expect(Not BendProtocol.Rows(wideResult, wideSetup, 1500)(0).Allowed, "Protokoll järgib Xpert 150 jõupiiri")
        Dim savedSettings = PressSettings.Active
        Try
            Dim oldSettings = PressSettings.CreateDefault()
            Dim old150 = oldSettings.Find(PressBrakeMachine.Xpert150Name)
            old150.WorkingLengthMm = Nothing
            PressSettings.Active = oldSettings
            Expect(PressBrakeMachine.LengthLimit(PressBrakeMachine.Xpert150Name).GetValueOrDefault() = 3100 AndAlso
                Not BendCalculator.CheckMachine(wideResult, wideSetup, 1000, 3200).CanBend, "Vanem tühi Xpert 150 tööpikkus ei jäta 3100 mm piiri kontrollimata.")
            old150.WorkingLengthMm = 3400
            old150.ForceTons = 170
            Expect(PressBrakeMachine.LengthLimit(PressBrakeMachine.Xpert150Name).GetValueOrDefault() = 3100 AndAlso
                PressBrakeMachine.ForceLimit(PressBrakeMachine.Xpert150Name) = 150, "Seaded ei suurenda pingi füüsilist piiri.")
            old150.WorkingLengthMm = 3000
            old150.ForceTons = 140
            Expect(PressBrakeMachine.LengthLimit(PressBrakeMachine.Xpert150Name).GetValueOrDefault() = 3000 AndAlso
                PressBrakeMachine.ForceLimit(PressBrakeMachine.Xpert150Name) = 140, "Töökoja rangem piir jääb alles.")
            oldSettings.Machines.Add(New PressProfile With {.Name = "Testpink", .ForceTons = 150})
            wideSetup.Machine = "Testpink"
            Dim partialCheck = BendCalculator.CheckMachine(wideResult, wideSetup, 1000)
            Expect(partialCheck.CanBend AndAlso Not partialCheck.IsComplete AndAlso partialCheck.Summary.Contains("tööpikkus teadmata"), "Võõra pingi tööpikkust ei oletata.")
        Finally
            wideSetup.Machine = PressBrakeMachine.Xpert150Name
            PressSettings.Active = savedSettings
        End Try
        Expect(Not BendCalculator.CheckMachine(limitedResult, limitedSetup, 500).CanBend, "Tööriista nurgapiir on keeld")
        Dim tooHeavy = BendCalculator.CheckMachine(heavy, heavySetup, 2000)
        Expect(Not tooHeavy.CanBend AndAlso Near(tooHeavy.RequiredTons, 358.8, 0.2) AndAlso tooHeavy.Problems.Any(Function(w) w.Contains("puudu ≈ 39 t") AndAlso w.Contains("V ≥ 57") AndAlso w.Contains("1784")), "2000 mm: " & String.Join(" | ", tooHeavy.Problems))
        Dim tooLong = BendCalculator.CheckMachine(BendCalculator.Calculate(New Double() {50, 50}, DimensionMode.Outer, dc), dc, 4200)
        Expect(Not tooLong.CanBend AndAlso tooLong.Problems.Any(Function(w) w.Contains("tööpikkus")) AndAlso tooLong.RequiredTons < 320, "4200 mm on pingist pikem")
        ' By Steel: BySofti PressForce 15 mm V120, 1186,9 mm → 152,5 t.
        Dim bySteel = BendCalculator.Calculate(New Double() {200, 200}, DimensionMode.Outer, Setup(data, BystronicData.GenericSteel, 15, 120, 15, 10))
        Expect(Near(BendCalculator.CheckMachine(bySteel, Setup(data, BystronicData.GenericSteel, 15, 120, 15, 10), 1186.88).RequiredTons, 152.5, 0.3), "By Steel jõud = BySoft")
        ' Tööriista nurgapiir: V32-85 (sisenurk ≥ 85°) ja paine 120° → hoiatus.
        Dim limited = limitedResult
        Expect(limited.Warnings.Any(Function(w) w.Contains("lubab sisenurka")), "Matriitsi nurgapiir")
        ' By Steel = BySofti üldkõver: tabel on koostatud ettevõtte BySofti programmide mahaarvamistest, seega tulemus = BySoft.
        For Each c In New(T As Double, V As Double, Rd As Double, Rp As Double, Angle As Double, Bd As Double)() {(3, 16, 2, 1, 90, 4.862), (10, 50, 5, 3, 90, 16.753), (15, 120, 15, 10, 90, 27.7316), (10, 50, 5, 3, 15, 1.4754)}
            Dim r = BendCalculator.Calculate(Flanges(100, c.Angle, 200), DimensionMode.Outer, Setup(data, BystronicData.GenericSteel, c.T, c.V, c.Rd, c.Rp))
            Expect(r.Bends(0).Source = BendSource.TableExact AndAlso Near(r.Bends(0).Deduction, c.Bd), $"By Steel t{c.T} V{c.V} {c.Angle}°: {r.Bends(0).Deduction} ({r.Bends(0).Source}; BySoft {c.Bd})")
        Next
        ' By Steel ilma tabelireata (t2 V16): valem ri = max(0,14·V; rp), k = 0,40 + hoiatus.
        Dim generic = BendCalculator.Calculate(Flanges(100, 90, 200), DimensionMode.Outer, Setup(data, BystronicData.GenericSteel, 2, 16, 2, 1))
        Expect(generic.Bends(0).Source = BendSource.Formula AndAlso Near(generic.Bends(0).Deduction, BendCalculator.ModelDeduction(90, 2.24, 0.4, 2)) AndAlso generic.Warnings.Count > 0, "By Steel valem: " & generic.Bends(0).Deduction)
        ' Nurga kontroll.
        Expect(BendCalculator.Validate(Flanges(50, 0.5, 50), dc) IsNot Nothing AndAlso BendCalculator.Validate(Flanges(50, 180, 50), dc) IsNot Nothing, "Nurk 1…179")
        ' Kinnitus 90° juures kandub teisele nurgale; kinnitatud detail nurkadega.
        Dim csv = Path.Combine(folder, "nurgad", VerifiedBends.FileName)
        VerifiedBends.Append(csv, New VerifiedRecord With {.Date = New DateTime(2026, 11, 30), .Material = "DC01", .Thickness = 3, .DieWidth = 16, .DieRadius = 2, .PunchRadius = 1, .Mode = DimensionMode.Outer, .Segments = New Double() {100, 100}, .FlatLength = 195.0})
        VerifiedBends.Append(csv, New VerifiedRecord With {.Date = New DateTime(2026, 11, 30), .Material = "DC01", .Thickness = 3, .DieWidth = 16, .DieRadius = 2, .PunchRadius = 1, .Mode = DimensionMode.Outer, .Segments = New Double() {40, 60}, .Angles = New Double() {-60}, .FlatLength = 97.0})
        Dim verified = VerifiedBends.Load(csv)
        Expect(verified.Problems.Count = 0 AndAlso verified.Records.Count = 2 AndAlso verified.Records(0).Angles Is Nothing AndAlso verified.Records(1).Angles(0) = -60, "CSV nurgad")
        Dim v90 = BendCalculator.Calculate(Flanges(80, 90, 80), DimensionMode.Outer, dc, verified)
        Expect(v90.Bends(0).Source = BendSource.VerifiedRecords AndAlso Near(v90.Bends(0).Deduction, 5.0), "Kinnitus 90°: ainult 90° kirjed (" & v90.Bends(0).Deduction & ")")
        Dim v60 = BendCalculator.Calculate(Flanges(80, 60, 80), DimensionMode.Outer, dc, verified)
        Expect(v60.Bends(0).Source = BendSource.VerifiedRecords AndAlso Near(v60.Bends(0).Deduction, 3), "Sama nurga mõõtmist peab kasutama 90° hinnangu asemel")
        Dim v55 = BendCalculator.Calculate(Flanges(80, 55, 80), DimensionMode.Outer, dc, verified)
        Expect(v55.Bends(0).Source = BendSource.VerifiedCorrected, "Mõõtmata nurgale jääb 90° kinnituse hinnang")
        Dim part = BendCalculator.Calculate(Flanges(40, -60, 60), DimensionMode.Outer, dc, verified)
        Expect(part.Bends(0).Source = BendSource.VerifiedPart AndAlso Near(part.FlatLength, 97.0), "Kinnitatud detail 60° paindega")
        Expect(BendCalculator.Calculate(Flanges(40, 60, 60), DimensionMode.Outer, dc, verified).Bends(0).Source <> BendSource.VerifiedPart,
            "Vastupidise paindesuunaga detail ei ole sama detail")
        Expect(BendCalculator.Calculate(Flanges(40, 90, 60), DimensionMode.Outer, dc, verified).Bends(0).Source = BendSource.VerifiedRecords, "Sama mõõduga, aga teise nurgaga detail ei ole sama detail")
        Dim angleOnlySetup = Setup(SyntheticData(), "TEST", 2, 20, 1, 1)
        Dim angleOnlyTable As New BendTableSet With {.Thickness = 2, .DieWidth = 20, .DieRadius = 2, .PunchRadius = 1}
        angleOnlyTable.Entries.Add(New BendTableEntry With {.Angle = 120, .DeltaX = 1.8})
        angleOnlySetup.Material.Tables.Add(angleOnlyTable)
        Dim nearestAngle = BendCalculator.Calculate(Flanges(50, 60, 75), DimensionMode.Outer, angleOnlySetup)
        Expect(nearestAngle.Value.Source = BendSource.TableNearTool AndAlso Near(nearestAngle.Value.Deduction, 1.8) AndAlso
            nearestAngle.Warnings.Any(Function(w) w.Contains("õlaraadius")), "90° reata nurgatabeli lähim tööriist peab olema märgistatud")
    End Sub

    ' 3D-vaate geomeetria: ristlõige, võrk ja projektsioon (sünteetiline tabel TEST t2 V16: ri = max(0,17·16; 1) = 2,72).
    ' Visand → ääred: Z (vasakule = üles, paremale = alla), peaaegu sirge jätk liidetakse, nurk ja pikkus ümardatakse.
    ' Klõps 3D-vaates → tabelirida: külgvaates L 50/50 esimese ääre keskel on rida 0, teise ääre keskel rida 1, detailist väljas -1.
    Private Sub Picking()
        Dim data = SyntheticData()
        Dim l = BendCalculator.Calculate(Flanges(50, 90, 50), DimensionMode.Outer, Setup(data, "TEST", 2, 16, 2, 1))
        Dim mesh = BendGeometry.BuildMesh(BendGeometry.BuildProfile(l), 100)
        Dim view = BendGeometry.Project(mesh, 0, 0)
        Dim minX = view.Min(Function(q) q.X.Min()), maxX = view.Max(Function(q) q.X.Max()), minY = view.Min(Function(q) q.Y.Min()), maxY = view.Max(Function(q) q.Y.Max())
        Dim rows As New HashSet(Of Integer)
        For i = 0 To 40
            For j = 0 To 40
                rows.Add(BendGeometry.PickRow(view, minX + (maxX - minX) * i / 40, minY + (maxY - minY) * j / 40))
            Next
        Next
        Expect(rows.Contains(0) AndAlso rows.Contains(1) AndAlso rows.Contains(-1) AndAlso rows.All(Function(r) r >= -1 AndAlso r <= 1), "Klõpsu rida 3D-vaates: " & String.Join(",", rows.OrderBy(Function(r) r)))
        Expect(BendGeometry.PickRow(view, maxX + 50, maxY + 50) = -1 AndAlso BendGeometry.PickRow(Nothing, 0, 0) = -1, "Klõps detailist väljas")
        ' Klõps eristab painet ja äärt (mõõdusildi jaoks): ruudustikust peab leiduma nii painde 0 kui ka äärte 0 ja 1 tabamusi.
        Dim hits As New HashSet(Of String)
        For i = 0 To 80
            For j = 0 To 80
                Dim onBend As Boolean
                Dim index = BendGeometry.PickElement(view, minX + (maxX - minX) * i / 80, minY + (maxY - minY) * j / 80, onBend)
                If index >= 0 Then hits.Add(If(onBend, "paine", "äär") & index.ToString())
            Next
        Next
        Expect(hits.Contains("paine0") AndAlso hits.Contains("äär0") AndAlso hits.Contains("äär1") AndAlso hits.Count = 3, "Klõps eristab painet ja äärt: " & String.Join(",", hits.OrderBy(Function(h) h)))
    End Sub

    Private Sub Sketch()
        Dim z = BendSketch.ToFlanges(New SimPoint() {New SimPoint(0, 0), New SimPoint(30, 0.4), New SimPoint(52, 0), New SimPoint(52, 98), New SimPoint(52, 98.2), New SimPoint(104, 98)})
        Expect(z.Count = 3 AndAlso Near(z(0).Length, 50) AndAlso Near(z(1).Length, 100) AndAlso Near(z(2).Length, 50) AndAlso Near(z(0).BendAngle, 90) AndAlso Near(z(1).BendAngle, 90) AndAlso z(0).Up AndAlso Not z(1).Up, "Visand Z: " & String.Join(" ", z.Select(Function(f) f.Length.ToString() & "/" & f.BendAngle.ToString() & "/" & f.Up.ToString())))
        Dim slanted = BendSketch.ToFlanges(New SimPoint() {New SimPoint(0, 0), New SimPoint(100, 0), New SimPoint(170, -73)})
        Expect(slanted.Count = 2 AndAlso Near(slanted(0).BendAngle, 45) AndAlso Not slanted(0).Up AndAlso Near(slanted(1).Length, 100), "Visand 46° → 45° alla")
        Expect(BendSketch.ToFlanges(New SimPoint() {New SimPoint(0, 0)}).Count = 0 AndAlso BendSketch.ToFlanges(Nothing).Count = 0, "Visand: liiga vähe punkte")
        ' Sama kuju 3D-vaates: Z lõpeb samas suunas, kust algas, ja kõrgemal.
        Dim data = SyntheticData()
        Dim profile = BendGeometry.BuildProfile(BendCalculator.Calculate(z, DimensionMode.Outer, Setup(data, "TEST", 2, 16, 2, 1)))
        Dim last = profile.FaceA.Count - 1
        Expect(profile.FaceA(last).Y > 50 AndAlso profile.FaceA(last).X > 50 AndAlso Near(profile.FaceA(last).Y, profile.FaceA(last - 1).Y, 0.01), "Visandi Z 3D-s sama kujuga")
    End Sub

    ' Otsus operaatorile: pingi keeld > teostamatu simulatsioon > tegemata simulatsioon (märgitud) > läbitud.
    Private Sub Status()
        Dim blocked = BendStatus.Decide(False, {"Pink: puudu 39 t", "Tempel lubab 160 t/m"}, SimulationState.Feasible, "")
        Expect(blocked.State = BendCheckState.Blocked AndAlso blocked.Icon = "✖" AndAlso blocked.Title = "Painutus blokeeritud" AndAlso blocked.Detail.Contains("puudu 39 t") AndAlso blocked.Detail.Contains("+1 veel"), "Olek: pingi keeld: " & blocked.ToString())
        Dim collision = BendStatus.Decide(True, Nothing, SimulationState.Infeasible, "Paine 2: detail põrkab templiga.")
        Expect(collision.State = BendCheckState.Blocked AndAlso collision.Detail.Contains("Paine 2"), "Olek: kokkupõrge blokeerib")
        Dim partialCheck = BendStatus.Decide(True, Nothing, SimulationState.NotRun, "Xpert 150 kokkupõrkemudel puudub.", machineCheckComplete:=False)
        Expect(partialCheck.State = BendCheckState.Incomplete AndAlso partialCheck.SimulationMissing AndAlso partialCheck.Detail.Contains("Xpert 150"), "Olek: osaline pingi kontroll")
        Dim noSim = BendStatus.Decide(True, Nothing, SimulationState.NotRun, "kuni 10 painet.")
        Expect(noSim.State = BendCheckState.Passed AndAlso noSim.Title = "Saab teha" AndAlso noSim.SimulationMissing AndAlso noSim.Icon = "✔" AndAlso
            noSim.Detail.Contains("kuni 10 painet"), "Olek: simulatsioon puudub: " & noSim.ToString())
        Dim obstacle = BendStatus.Decide(True, Nothing, SimulationState.NotRun, "Simulatsioon peatus oletusliku tala juures.", possibleObstacle:=True)
        Expect(obstacle.State = BendCheckState.Incomplete AndAlso obstacle.Detail.Contains("tala"), "Olek: võimalik takistus ei ole roheline")
        Dim alternativeCheck = BendStatus.WithAlternative("V50", "P05", False)
        Expect(alternativeCheck.State = BendCheckState.Alternative AndAlso alternativeCheck.Detail.Contains("(V50 / P05)") AndAlso
            alternativeCheck.Detail.Contains("kontroll osaline"), "Olek: teised tööriistad, osaline kontroll")
        Dim edge = BendStatus.Decide(True, Nothing, SimulationState.Feasible, "", advisory:="Paine 2 on serva lähedal. Küsi operaatorilt üle.")
        Expect(edge.State = BendCheckState.Incomplete AndAlso edge.Title = "Küsi operaatorilt üle" AndAlso edge.Detail.Contains("serva lähedal"), "Servahoiatus jääb nähtavaks ka läbitud simulatsiooniga.")
        Dim mixed = BendStatus.Decide(True, Nothing, SimulationState.NotRun, "Xpert 150 kokkupõrkemudel puudub.", False, "Templi pikkus kinnitamata.")
        Expect(mixed.Detail.Contains("Templi pikkus") AndAlso mixed.Detail.Contains("Xpert 150"), "Pingi ja tööriista piiranguid näidatakse koos.")
        Dim withCollision = BendStatus.Decide(True, Nothing, SimulationState.Infeasible, "Kokkupõrge templiga.", advisory:="Paine serva lähedal.")
        Expect(withCollision.State = BendCheckState.Blocked AndAlso withCollision.Detail.Contains("templiga"), "Hoiatus ei varja kontrollitud kokkupõrget.")
        Dim passed = BendStatus.Decide(True, New String() {}, SimulationState.Feasible, "")
        Expect(passed.State = BendCheckState.Passed AndAlso Not passed.SimulationMissing AndAlso passed.Icon = "✔" AndAlso passed.Title = "Saab teha", "Olek: läbitud")
        Expect(BendStatus.NoInput("Rida 2: äär peab olema arv.").ToString() = "○  Sisend puudub — Rida 2: äär peab olema arv." AndAlso BendStatus.Calculating().ToString() = "…  Arvutan", "Olek: sisend puudub / arvutan")
    End Sub

    ' Ülesanne #5: lahtri kontroll, kleepimine, protokoll, tööriistapaaride soovitus, akna seaded.
    Private Sub InputAndProtocol()
        Expect(BendInput.CheckLength("50,5") Is Nothing AndAlso BendInput.CheckLength("50.5") Is Nothing AndAlso BendInput.CheckLength("1 250") Is Nothing AndAlso BendInput.CheckLength("abc").Contains("ei ole arv") AndAlso BendInput.CheckLength("0").Contains("suurem") AndAlso BendInput.CheckLength("").Contains("Sisesta"), "Lahter: pikkus")
        Expect(BendInput.CheckAngle("90") Is Nothing AndAlso BendInput.CheckAngle("45,5") Is Nothing AndAlso BendInput.CheckAngle("180").Contains("1…179") AndAlso BendInput.CheckAngle("x9").Contains("ei ole arv"), "Lahter: nurk")
        ' Excel: tabulaatoriga veerud, päis, koma kümnendkohana, miinus = alla, suuna tekst.
        Dim pasted = BendInput.ParsePaste("Äär" & vbTab & "Nurk" & vbTab & "Suund" & vbCrLf & "50,5" & vbTab & "90" & vbTab & "Üles" & vbCrLf & "100" & vbTab & "-45" & vbCrLf & "30" & vbTab & "60" & vbTab & "alla" & vbCrLf & "25" & vbCrLf)
        Expect(pasted.Count = 4 AndAlso Near(pasted(0).Length, 50.5) AndAlso pasted(0).Up AndAlso Near(pasted(1).BendAngle, 45) AndAlso Not pasted(1).Up AndAlso Near(pasted(2).BendAngle, 60) AndAlso Not pasted(2).Up AndAlso Near(pasted(3).Length, 25) AndAlso Near(pasted(3).BendAngle, 90), "Kleepimine Excelist: " & pasted.Count.ToString())
        Dim oneLine = BendInput.ParsePaste("50 100 50")
        Expect(oneLine.Count = 3 AndAlso Near(oneLine(1).Length, 100) AndAlso Near(oneLine(0).BendAngle, 90), "Kleepimine ühe reana")
        Try
            BendInput.ParsePaste("50" & vbTab & "90" & vbLf & "viga" & vbTab & "90")
            Expect(False, "Kleepimine: vigane rida peab andma vea")
        Catch ex As FormatException
            Expect(ex.Message.Contains("rida 2"), "Kleepimise viga nimetab rea: " & ex.Message)
        End Try
        ' Protokoll: U 50/100/50, 10 mm S355MC, V50 + P12SR (lubab 160 t/m, vaja ≈ 179) → mõlemad painded "EI".
        Dim data = BystronicData.LoadEmbedded()
        Dim heavy As New BendSetup With {.Material = data.Material("S355MC"), .Thickness = 10, .Die = data.Dies.First(Function(d) d.Name.Trim() = "V50-60"), .Punch = data.Punches.First(Function(p) p.Name.StartsWith("P12SR"))}
        Dim heavyResult = BendCalculator.Calculate(Flanges(80, 90, 150, 90, 80), DimensionMode.Outer, heavy)
        Dim protocol = BendProtocol.Rows(heavyResult, heavy, 1000)
        Expect(protocol.Count = 2 AndAlso Not protocol(0).Allowed AndAlso Near(protocol(0).TonsPerMetre, 179.4, 0.1) AndAlso Near(protocol(0).LimitTonsPerMetre, 160) AndAlso Near(protocol(0).RequiredTons, 179.4, 0.1) AndAlso Near(protocol(1).Angle, 90), "Protokoll: " & protocol.Count.ToString())
        Dim text = BendProtocol.ToText(protocol)
        Dim textLines = text.Split(New String() {Environment.NewLine}, StringSplitOptions.None)
        Expect(textLines.Length = 3 AndAlso textLines(0).Split(vbTab).Length = BendProtocol.Headers.Length AndAlso textLines(1).Split(vbTab).Length = BendProtocol.Headers.Length AndAlso textLines(1).EndsWith("EI"), "Protokolli tekst: " & textLines.Length.ToString())
        ' Soovitus: sama detail → ükski pakutud paar ei tohi olla keelatud; esimene on tabelis ja koormus jääb piiri alla.
        Dim suggestions = BendAdvisor.Suggest(data, data.Material("S355MC"), 10, Flanges(80, 90, 150, 90, 80), DimensionMode.Outer, 1000)
        Expect(suggestions.Count > 0 AndAlso suggestions.Count <= 8, "Soovitus: paare " & suggestions.Count.ToString())
        For Each suggestion In suggestions
            Dim setup As New BendSetup With {.Material = data.Material("S355MC"), .Thickness = 10, .Die = suggestion.Die, .Punch = suggestion.Punch}
            Dim verdict = BendCalculator.CheckMachine(BendCalculator.Calculate(Flanges(80, 90, 150, 90, 80), DimensionMode.Outer, setup), setup, 1000)
            Expect(verdict.CanBend AndAlso Not suggestion.Punch.Name.StartsWith("R900") AndAlso (Double.IsNaN(suggestion.LimitTonsPerMetre) OrElse suggestion.TonsPerMetre <= suggestion.LimitTonsPerMetre), "Soovitatud paar peab olema lubatud: " & suggestion.Die.Name & " + " & suggestion.Punch.Name)
        Next
        Expect(Not suggestions.Any(Function(x) x.Die.Name.Trim() = "V50-60" AndAlso x.Punch.Name.StartsWith("P12SR")), "Soovitus ei paku keelatud paari")
        Expect(suggestions.GroupBy(Function(x) x.Die.Name).All(Function(g) g.Count() <= 2), "Soovitus: kuni kaks templit matriitsi kohta")
        Expect(BendAdvisor.Suggest(data, data.Material("S355MC"), 10, Flanges(80, 90, 150, 90, 80), DimensionMode.Outer, 5000).Count = 0, "Soovitus: 5 m paine ei mahu pinki")
        ' Raadiuse järgi tööriist: praegune paar jääb, kui raadius juba klapib; suurem raadius → sama matriits ja suurema raadiusega tempel;
        ' väiksem raadius → kitsam matriits; kättesaamatu raadius → lähim, märgitud ebatäpseks; raadiustempel ei tohi olla matriitsist laiem.
        Dim inox = data.Material("1.4301")
        Dim die24 = data.Dies.First(Function(d) d.Name.Trim() = "V24-30"), thinPunch = data.Punches.First(Function(p) p.Name.Trim() = "P02R-175")
        Dim nowRadius = BendAdvisor.RadiusOf(inox, 3, die24, thinPunch)
        Dim same = BendAdvisor.ForRadius(data, inox, 3, nowRadius, die24, thinPunch)
        Expect(same IsNot Nothing AndAlso same.Exact AndAlso Not same.DieChanged AndAlso Not same.PunchChanged AndAlso same.Die Is die24, "Raadius: sama raadius ei vaheta tööriista")
        Dim bigger = BendAdvisor.ForRadius(data, inox, 3, 6, die24, thinPunch)
        Expect(bigger.Exact AndAlso Not bigger.DieChanged AndAlso bigger.PunchChanged AndAlso Near(bigger.Punch.Radius, 6) AndAlso Near(bigger.Radius, 6), "Raadius 6: sama matriits, tempel R6 (" & bigger.Die.Name & " / " & bigger.Punch.Name & ")")
        Dim smaller = BendAdvisor.ForRadius(data, inox, 3, 3, die24, thinPunch)
        Expect(smaller.Exact AndAlso smaller.DieChanged AndAlso smaller.Die.OpeningWidth < 24 AndAlso Near(smaller.Radius, 3), "Raadius 3: kitsam matriits (" & smaller.Die.Name & " / " & smaller.Punch.Name & ")")
        Dim tiny = BendAdvisor.ForRadius(data, inox, 3, 0.5, die24, thinPunch)
        Expect(tiny IsNot Nothing AndAlso Not tiny.Exact AndAlso tiny.Radius > 0.5 AndAlso tiny.Radius < nowRadius, "Raadius 0,5: lähim võimalik " & tiny.Radius.ToString(CultureInfo.InvariantCulture))
        For Each wanted In New Double() {1, 2, 3, 4, 5, 6, 8, 10, 15, 30}
            Dim choice = BendAdvisor.ForRadius(data, inox, 3, wanted, die24, thinPunch)
            Expect(choice IsNot Nothing AndAlso choice.Die.OpeningWidth >= 2 * (choice.Punch.Radius + 3) - 0.001 AndAlso Not choice.Punch.Name.StartsWith("R900") AndAlso
                Near(choice.Radius, BendAdvisor.RadiusOf(inox, 3, choice.Die, choice.Punch)), "Raadius " & wanted.ToString(CultureInfo.InvariantCulture) & ": tempel mahub matriitsi")
        Next
        Expect(BendAdvisor.ForRadius(data, inox, 3, 0, die24, thinPunch) Is Nothing AndAlso BendAdvisor.ForRadius(Nothing, inox, 3, 5, die24, thinPunch) Is Nothing AndAlso Double.IsNaN(BendAdvisor.RadiusOf(inox, 3, Nothing, thinPunch)), "Raadius: vigane sisend")
        ' Akna seaded: edasi-tagasi ja vigane fail.
        Dim window As New BendWindowSettings With {.Left = -1200, .Top = 40, .Width = 1440, .Height = 900, .Maximized = True, .SideBySide = False, .DetailsOpen = True, .ShowHelpTexts = True, .LastFolder = "C:\Töö\DXF = proov", .ExportFolder = "C:\Väljund\Valmis", .Machine = "Xpert 150"}
        Dim back = BendWindowSettings.Parse(window.ToText())
        Expect(back.Machine = "Xpert 150" AndAlso back.Left = -1200 AndAlso back.Top = 40 AndAlso back.Width = 1440 AndAlso back.Height = 900 AndAlso back.Maximized AndAlso Not back.SideBySide AndAlso back.DetailsOpen AndAlso back.ShowHelpTexts AndAlso back.LastFolder = window.LastFolder AndAlso back.ExportFolder = window.ExportFolder AndAlso back.HasBounds, "Akna seaded edasi-tagasi")
        Dim broken = BendWindowSettings.Parse("width=abc" & vbLf & "jama" & vbLf & "=5")
        Expect(Not broken.HasBounds AndAlso broken.SideBySide AndAlso Not broken.ShowHelpTexts AndAlso broken.LastFolder = "", "Akna seaded: vigane fail annab vaikeväärtused")
        Dim settingsFile = Path.Combine(folder, "aken", "painde-aken.txt")
        window.Save(settingsFile)
        Expect(BendWindowSettings.Load(settingsFile).Width = 1440 AndAlso Not BendWindowSettings.Load(Path.Combine(folder, "puudub.txt")).HasBounds, "Akna seaded failis")
    End Sub

    ' Sünteetiline külgvaade: leht kahe paralleelse joonena, painded kaarepaaridena (sama ehitus mis BendGeometry.BuildProfile-il).
    Private Function SideView(flats As Double(), angles As Double(), ups As Boolean(), ri As Double, t As Double, originX As Double, originY As Double, Optional mirror As Boolean = False) As List(Of DrawSegment)
        Dim list As New List(Of DrawSegment)
        Dim px = originX, py = originY, heading = 0.0
        Dim sign = If(mirror, -1.0, 1.0)
        Dim place = Function(x As Double) originX + sign * (x - originX)
        Dim addLine = Sub(x1 As Double, y1 As Double, x2 As Double, y2 As Double) list.Add(DrawSegment.Line(place(x1), y1, place(x2), y2))
        Dim addArc = Sub(cx As Double, cy As Double, r As Double, a0 As Double, a1 As Double)
                         ' Peegeldus x-teljel: nurk → π − nurk ja kaare suund pöördub.
                         If mirror Then list.Add(DrawSegment.Arc(place(cx), cy, r, Math.PI - a1, Math.PI - a0)) Else list.Add(DrawSegment.Arc(cx, cy, r, a0, a1))
                     End Sub
        addLine(px, py, px - Math.Sin(heading) * t, py + Math.Cos(heading) * t)
        For i = 0 To flats.Length - 1
            Dim nx = -Math.Sin(heading), ny = Math.Cos(heading), dx = Math.Cos(heading), dy = Math.Sin(heading)
            ' Pind A üheks jooneks, pind B kaheks tükiks (nagu ava serv seda joonisel jagab).
            addLine(px, py, px + dx * flats(i), py + dy * flats(i))
            addLine(px + nx * t, py + ny * t, px + nx * t + dx * flats(i) / 2, py + ny * t + dy * flats(i) / 2)
            addLine(px + nx * t + dx * flats(i) / 2, py + ny * t + dy * flats(i) / 2, px + nx * t + dx * flats(i), py + ny * t + dy * flats(i))
            px += dx * flats(i) : py += dy * flats(i)
            If i = flats.Length - 1 Then Exit For
            Dim beta = angles(i) * Math.PI / 180
            If ups(i) Then
                Dim cx = px + nx * (t + ri), cy = py + ny * (t + ri), a0 = heading - Math.PI / 2
                addArc(cx, cy, ri + t, a0, a0 + beta)
                addArc(cx, cy, ri, a0, a0 + beta)
                px = cx + (ri + t) * Math.Cos(a0 + beta) : py = cy + (ri + t) * Math.Sin(a0 + beta)
                heading += beta
            Else
                Dim cx = px - nx * ri, cy = py - ny * ri, a1 = heading + Math.PI / 2
                addArc(cx, cy, ri, a1 - beta, a1)
                addArc(cx, cy, ri + t, a1 - beta, a1)
                px = cx + ri * Math.Cos(a1 - beta) : py = cy + ri * Math.Sin(a1 - beta)
                heading -= beta
            End If
        Next
        addLine(px, py, px - Math.Sin(heading) * t, py + Math.Cos(heading) * t)
        Return list
    End Function

    ' 2D-joonise külgvaatest profiil: Z 23/36/22 sirgete osadega, t 2, r 2 → välismõõdud 27/44/26; peegelvaade ja pealtvaate ümar nurk ei sega.
    ' ANALYYS 30.11.2026 §3.1 ja §3.0: soovitused töökoja statistika järgi; painutajate reeglid failist (sisse ehitatud + kasutaja fail).
    ' Xpert 150 pingi enda 90° tabel (BOS): kehtib ainult pingil Xpert 150 ja täpse võtmega; kinnitused on sellest eespool.
    Private Sub Xpert150PressTable()
        Dim data = BystronicData.LoadEmbedded()
        Dim rows90 = PressTable.Xpert150.Where(Function(r) Math.Abs(r.Angle - 90) < 0.001).ToList()
        ' 77 rida pingi BOS-ist (25 erineb, 52 puudub) + töökojas mõõdetud read (liik mõõdetud, 10.12.2026: roostevaba t1,5 V10-30 + P02R-175).
        Expect(rows90.Count = 79 AndAlso rows90.Where(Function(r) r.Kind = "erineb").Count() = 25 AndAlso rows90.Where(Function(r) r.Kind = "mõõdetud").Count() = 2,
            "Xpert 150 tabeli 90° read: " & rows90.Count)
        Dim saved = BendRules.Active
        Try
            BendRules.Active = BendRules.LoadEmbedded()
            Dim s150 = Setup(data, "S355MC", 3, 16, 2, 1) : s150.Machine = PressBrakeMachine.Xpert150Name
            Dim s320 = Setup(data, "S355MC", 3, 16, 2, 1) : s320.Machine = "Xpert 320"
            Dim one = New Double() {50, 100}
            Dim r150 = BendCalculator.Calculate(one, DimensionMode.Outer, s150)
            Expect(r150.Value.Source = BendSource.PressTable AndAlso Near(r150.Value.Deduction, 4.97) AndAlso Near(r150.FlatLength, 145.03) AndAlso r150.Value.Detail.Contains("BySoft"),
                "Xpert 150 S355MC 3 mm V16 rd2 rp1: " & r150.Value.Deduction & " (" & r150.Value.Source.ToString() & ", " & r150.Value.Detail & ")")
            Expect(BendCalculator.SourceText(r150.Value.Source) = "Pingi paindetabel" AndAlso BendProtocol.Rows(r150, s150, 500)(0).Source = "Pingi paindetabel", "Protokolli allikas")
            Dim r320 = BendCalculator.Calculate(one, DimensionMode.Outer, s320)
            Expect(r320.Value.Source = BendSource.TableExact AndAlso Near(r320.Value.Deduction, 5.33), "Xpert 320 jääb BySofti tabelile: " & r320.Value.Deduction)
            Dim unset = Setup(data, "S355MC", 3, 16, 2, 1)
            Expect(BendCalculator.Calculate(one, DimensionMode.Outer, unset).Value.Source = BendSource.TableExact, "Pingita seadistus jääb BySofti tabelile")
            ' Teine erinev võti ja BySoftis puuduvad tabelid.
            Dim s4 = Setup(data, "S355MC", 4, 24, 3, 3) : s4.Machine = PressBrakeMachine.Xpert150Name
            Expect(Near(BendCalculator.Calculate(one, DimensionMode.Outer, s4).Value.Deduction, 6.8), "Xpert 150 S355MC 4 mm V24 rd3 rp3 = 6,80")
            For Each missing In rows90.Where(Function(r) r.Kind = "puudub")
                Dim sMissing = Setup(data, missing.Material, missing.Thickness, missing.DieWidth, missing.DieRadius, missing.PunchRadius) : sMissing.Machine = PressBrakeMachine.Xpert150Name
                Dim rMissing = BendCalculator.Calculate(one, DimensionMode.Outer, sMissing)
                Expect(rMissing.Value.Source = BendSource.PressTable AndAlso Near(rMissing.Value.Deduction, missing.Deduction) AndAlso Not rMissing.Warnings.Any(Function(w) w.Contains("valemiga") OrElse w.Contains("lähima")),
                    "BySoftis puuduv tabel tuleb pingi tabelist: " & missing.Material & " " & missing.ToString() & " " & rMissing.Value.Deduction & " " & String.Join(" | ", rMissing.Warnings))
            Next
            For Each differing In rows90.Where(Function(r) r.Kind = "erineb")
                Dim sDiff = Setup(data, differing.Material, differing.Thickness, differing.DieWidth, differing.DieRadius, differing.PunchRadius)
                Dim bySoft = BendCalculator.Calculate(one, DimensionMode.Outer, sDiff).Value
                sDiff.Machine = PressBrakeMachine.Xpert150Name
                Dim press = BendCalculator.Calculate(one, DimensionMode.Outer, sDiff).Value
                Expect(bySoft.Source = BendSource.TableExact AndAlso Near(bySoft.Deduction, differing.BySoft) AndAlso press.Source = BendSource.PressTable AndAlso Near(press.Deduction, differing.Deduction),
                    "Erinev rida: " & differing.Material & " " & differing.ToString() & " BySoft " & bySoft.Deduction & ", pink " & press.Deduction)
            Next
            ' Rida, mis on BySoftiga sama (DC01 3 mm V16), jääb BySofti tabelile ka Xpert 150-l.
            Dim dc = Setup(data, "DC01", 3, 16, 2, 1) : dc.Machine = PressBrakeMachine.Xpert150Name
            Dim rDc = BendCalculator.Calculate(one, DimensionMode.Outer, dc)
            Expect(rDc.Value.Source = BendSource.TableExact AndAlso Near(rDc.Value.Deduction, 4.85), "DC01 Xpert 150: " & rDc.Value.Deduction)
            ' Muu nurk: nurgarida tuleb BySofti tabelist, 90° alus pingi tabelist.
            Dim angled = BendCalculator.Calculate(Flanges(50, 45, 100), DimensionMode.Outer, s150)
            Expect(angled.Bends(0).Source <> BendSource.PressTable AndAlso Double.IsFinite(angled.Bends(0).Deduction), "Muu nurk: " & angled.Bends(0).Source.ToString())
            ' Töökoja kinnitus (kinnitatud.csv) on pingi tabelist eespool.
            Dim verified As New VerifiedBends
            verified.Records.Add(New VerifiedRecord With {.Machine = PressBrakeMachine.Xpert150Name, .Material = "S355MC", .Thickness = 3, .DieWidth = 16, .DieRadius = 2, .PunchRadius = 1,
                .DieName = s150.Die.Name, .PunchName = s150.Punch.Name, .Mode = DimensionMode.Outer, .Segments = {40.0, 60.0}, .FlatLength = 94.8})
            Dim confirmed = BendCalculator.Calculate(one, DimensionMode.Outer, s150, verified)
            Expect(confirmed.Value.Source = BendSource.VerifiedRecords AndAlso Near(confirmed.Value.Deduction, 5.2) AndAlso confirmed.TableValue.Source = BendSource.PressTable AndAlso Near(confirmed.TableValue.Deduction, 4.97),
                "Kinnitus on pingi tabelist eespool: " & confirmed.Value.Deduction & " (" & confirmed.Value.Source.ToString() & ")")
            Dim samePart = BendCalculator.Calculate(New Double() {40, 60}, DimensionMode.Outer, s150, verified)
            Expect(samePart.Value.Source = BendSource.VerifiedPart AndAlso Near(samePart.FlatLength, 94.8), "Sama detaili kinnitus Xpert 150-l")
        Finally
            BendRules.Active = saved
        End Try
    End Sub

    ' Xpert 150 komplekt: manustatud tabel = repo fail Bending/Press/xpert150_90.csv rida-realt; ühe võtme peal kogu allikate järjekord
    ' kinnitus → pingi tabel → BySofti tabel → mudel/valem (iga kiht eemaldatakse kordamööda).
    Private Sub Xpert150SourceOrder()
        Dim csvPath = RepoFile(Path.Combine("DxfSorter.Core", "Bending", "Press", "xpert150_90.csv"))
        Dim fromFile = PressTable.Parse(File.ReadAllText(csvPath, Encoding.UTF8))
        fromFile.AddRange(PressTable.Parse(File.ReadAllText(RepoFile(Path.Combine("DxfSorter.Core", "Bending", "Press", "xpert150_nurgad.csv")), Encoding.UTF8)))
        Expect(fromFile.Count = PressTable.Xpert150.Count, "Manustatud Xpert 150 tabel ei vasta failile: " & fromFile.Count & " vs " & PressTable.Xpert150.Count)
        For i = 0 To fromFile.Count - 1
            Dim f = fromFile(i), e = PressTable.Xpert150(i)
            Expect(SamePressKey(e, f.Material, f.Thickness, f.DieWidth, f.DieRadius, f.PunchRadius, f.Angle) AndAlso Near(e.Deduction, f.Deduction) AndAlso e.Kind = f.Kind,
                "Xpert 150 rida " & (i + 1) & ": fail " & f.Material & " " & f.ToString() & " " & f.Deduction & ", manustatud " & e.Material & " " & e.ToString() & " " & e.Deduction)
        Next
        ' Vaikeseadistuse Xpert 150 profiil kannab kõik read (sh nurga) üle; Xpert 320 profiilil tabelit ei ole.
        Dim defaults = PressSettings.CreateDefault()
        Dim profile150 = defaults.Find(PressBrakeMachine.Xpert150Name)
        Expect(profile150.Table.Count = fromFile.Count AndAlso fromFile.All(Function(f) profile150.Table.Any(Function(r) SamePressKey(r, f.Material, f.Thickness, f.DieWidth, f.DieRadius, f.PunchRadius, f.Angle) AndAlso Near(r.Deduction, f.Deduction))),
            "Xpert 150 vaikeprofiil ei vasta tabelile")
        Expect(defaults.Find(PressBrakeMachine.Xpert320Name).Table.Count = PressTable.Xpert320.Count, "Xpert 320 vaikeprofiilis on ainult mõõdetud read (xpert320.csv)")

        Dim data = BystronicData.LoadEmbedded()
        Dim one = New Double() {50, 100}
        Dim savedRules = BendRules.Active, savedPress = PressSettings.Active
        Try
            BendRules.Active = BendRules.LoadEmbedded()
            ' Iga faili rida 90° painde juures: Xpert 150 → pingi tabel, Xpert 320 → mitte kunagi pingi tabel.
            For Each f In fromFile.Where(Function(r) Math.Abs(r.Angle - 90) < 0.001)
                Dim s = Setup(data, f.Material, f.Thickness, f.DieWidth, f.DieRadius, f.PunchRadius)
                s.Machine = PressBrakeMachine.Xpert150Name
                Dim r150 = BendCalculator.Calculate(one, DimensionMode.Outer, s)
                Expect(r150.Value.Source = BendSource.PressTable AndAlso Near(r150.Value.Deduction, f.Deduction) AndAlso Near(r150.FlatLength, 150 - f.Deduction),
                    "Xpert 150 fail " & f.Material & " " & f.ToString() & ": " & r150.Value.Source.ToString() & " " & r150.Value.Deduction)
                s.Machine = PressBrakeMachine.Xpert320Name
                Expect(BendCalculator.Calculate(one, DimensionMode.Outer, s).Value.Source <> BendSource.PressTable, "Xpert 320 ei kasuta pingi tabelit: " & f.Material & " " & f.ToString())
            Next

            ' 1) BySoftis olemas ja erinev võti; 2) BySoftis puuduv võti (mudel/valem, kui pingi tabelit ei ole).
            For Each kind In {"erineb", "puudub"}
                Dim row = fromFile.First(Function(r) r.Kind = kind AndAlso Math.Abs(r.Angle - 90) < 0.001)
                Dim s = Setup(data, row.Material, row.Thickness, row.DieWidth, row.DieRadius, row.PunchRadius)
                s.Machine = PressBrakeMachine.Xpert150Name
                Dim verified As New VerifiedBends
                verified.Records.Add(New VerifiedRecord With {.Machine = PressBrakeMachine.Xpert150Name, .Material = row.Material, .Thickness = row.Thickness,
                    .DieWidth = row.DieWidth, .DieRadius = row.DieRadius, .PunchRadius = row.PunchRadius, .DieName = s.Die.Name, .PunchName = s.Punch.Name,
                    .Mode = DimensionMode.Outer, .Segments = {40.0, 60.0}, .FlatLength = 100 - (row.Deduction + 0.4)})
                Dim level1 = BendCalculator.Calculate(one, DimensionMode.Outer, s, verified)
                Expect(level1.Value.Source = BendSource.VerifiedRecords AndAlso Near(level1.Value.Deduction, row.Deduction + 0.4) AndAlso level1.TableValue.Source = BendSource.PressTable,
                    "Järjekord " & kind & " 1 (kinnitus): " & level1.Value.Source.ToString() & " " & level1.Value.Deduction)
                Dim level2 = BendCalculator.Calculate(one, DimensionMode.Outer, s)
                Expect(level2.Value.Source = BendSource.PressTable AndAlso Near(level2.Value.Deduction, row.Deduction), "Järjekord " & kind & " 2 (pingi tabel): " & level2.Value.Source.ToString())
                ' Pingi tabel tühjaks: alles jääb BySoft (erineb) või mudel/valem (puudub).
                Dim noPress = PressSettings.CreateDefault()
                noPress.Find(PressBrakeMachine.Xpert150Name).Table.Clear()
                PressSettings.Active = noPress
                Dim level3 = BendCalculator.Calculate(one, DimensionMode.Outer, s)
                If kind = "erineb" Then
                    Expect(level3.Value.Source = BendSource.TableExact AndAlso Near(level3.Value.Deduction, row.BySoft), "Järjekord erineb 3 (BySoft): " & level3.Value.Source.ToString() & " " & level3.Value.Deduction)
                    ' BySofti tabel samuti eemale (teine materjali paksus sama V-ga puudub) → mudel/valem: tööriist, mida tabelis ei ole.
                    Dim bare = Setup(data, row.Material, row.Thickness, 200, row.DieRadius, row.PunchRadius) : bare.Machine = PressBrakeMachine.Xpert150Name
                    Dim level4 = BendCalculator.Calculate(one, DimensionMode.Outer, bare)
                    Expect(level4.Value.Source = BendSource.Formula, "Järjekord erineb 4 (valem): " & level4.Value.Source.ToString())
                Else
                    Expect(level3.Value.Source <> BendSource.PressTable AndAlso level3.Value.Source <> BendSource.TableExact, "Järjekord puudub 3 (ilma pingi tabelita ei ole täpset rida): " & level3.Value.Source.ToString())
                End If
                PressSettings.Active = savedPress
            Next
        Finally
            BendRules.Active = savedRules
            PressSettings.Active = savedPress
        End Try
    End Sub

    ' 1.12.9: Xpert 150 pingi tabeli muud nurgad (BOS, xpert150_nurgad.csv). Iga rida Xpert 150-l allikaga PressTable ja faili väärtusega,
    ' Xpert 320-l mitte kunagi; vana (ainult 90° ridadega) salvestatud seadistus saab read lugemisel juurde; Xpert 320 proovid 90°.
    Private Sub Xpert150Angles()
        Dim angleRows = PressTable.Parse(File.ReadAllText(RepoFile(Path.Combine("DxfSorter.Core", "Bending", "Press", "xpert150_nurgad.csv")), Encoding.UTF8))
        Expect(angleRows.Count = 934 AndAlso angleRows.All(Function(r) r.Angle >= 1 AndAlso r.Angle <= 179 AndAlso Math.Abs(r.Angle - 90) >= 0.001 AndAlso (r.Kind = "erineb" OrElse r.Kind = "puudub")),
            "Xpert 150 nurgaread: " & angleRows.Count)
        Expect(angleRows.Where(Function(r) r.Angle > 90).Count() = 190 AndAlso angleRows.Where(Function(r) r.Kind = "erineb").Count() = 107, "Xpert 150 teravnurga / erinevad read")
        Dim data = BystronicData.LoadEmbedded()
        Dim savedRules = BendRules.Active, savedPress = PressSettings.Active
        Try
            BendRules.Active = BendRules.LoadEmbedded()
            PressSettings.Active = PressSettings.CreateDefault()
            For Each f In angleRows
                Dim s = Setup(data, f.Material, f.Thickness, f.DieWidth, f.DieRadius, f.PunchRadius)
                s.Machine = PressBrakeMachine.Xpert150Name
                Dim bent = Flanges(80, f.Angle, 120)
                Dim r150 = BendCalculator.Calculate(bent, DimensionMode.Outer, s)
                Expect(r150.Bends(0).Source = BendSource.PressTable AndAlso Near(r150.Bends(0).Deduction, f.Deduction) AndAlso r150.Bends(0).Detail.Contains("Xpert 150"),
                    "Xpert 150 nurgarida " & f.Material & " " & f.ToString() & " " & f.Angle & "°: " & r150.Bends(0).Source.ToString() & " " & r150.Bends(0).Deduction)
                s.Machine = PressBrakeMachine.Xpert320Name
                Dim r320 = BendCalculator.Calculate(bent, DimensionMode.Outer, s)
                Expect(r320.Bends(0).Source <> BendSource.PressTable, "Xpert 320 ei kasuta pingi nurgarida: " & f.Material & " " & f.ToString() & " " & f.Angle & "°")
                ' BySoftis olemas ja erinev rida: Xpert 320 annab BySofti väärtuse (S355MC teravnurgal teisendatud teravnurgani, ~ bysoft-veerg).
                If f.Kind = "erineb" AndAlso f.Angle < 90 Then
                    Expect(Near(r320.Bends(0).Deduction, f.BySoft, 0.002), "Xpert 320 BySofti nurgarida " & f.Material & " " & f.ToString() & " " & f.Angle & "°: " & r320.Bends(0).Deduction & " vs " & f.BySoft)
                End If
            Next
            ' Kinnitus on ka muu nurga juures pingi tabelist eespool (90° kinnitus kantakse k kaudu üle; allikas ei ole PressTable).
            Dim acute = angleRows.First(Function(r) r.Material = "S355MC" AndAlso r.Angle > 90)
            Dim sv = Setup(data, acute.Material, acute.Thickness, acute.DieWidth, acute.DieRadius, acute.PunchRadius)
            sv.Machine = PressBrakeMachine.Xpert150Name
            Dim base90 = BendCalculator.Calculate(New Double() {50, 100}, DimensionMode.Outer, sv).Value.Deduction
            Dim verified As New VerifiedBends
            verified.Records.Add(New VerifiedRecord With {.Machine = PressBrakeMachine.Xpert150Name, .Material = acute.Material, .Thickness = acute.Thickness,
                .DieWidth = acute.DieWidth, .DieRadius = acute.DieRadius, .PunchRadius = acute.PunchRadius, .DieName = sv.Die.Name, .PunchName = sv.Punch.Name,
                .Mode = DimensionMode.Outer, .Segments = {40.0, 60.0}, .FlatLength = 100 - (base90 + 0.3)})
            Dim confirmedAcute = BendCalculator.Calculate(Flanges(80, acute.Angle, 120), DimensionMode.Outer, sv, verified)
            Expect(confirmedAcute.TableValues(0).Source = BendSource.PressTable AndAlso confirmedAcute.Bends(0).Source <> BendSource.PressTable,
                "Kinnitus muu nurga juures: " & confirmedAcute.Bends(0).Source.ToString())

            ' Vana seadistus (ainult 90° read) → lugemisel lisanduvad nurgaread; käsitsi muudetud rida jääb alles.
            Dim oldFolder = Path.Combine(folder, "press-old")
            Dim old = PressSettings.CreateDefault()
            Dim t150 = old.Find(PressBrakeMachine.Xpert150Name).Table
            t150.RemoveAll(Function(r) Math.Abs(r.Angle - 90) >= 0.001)
            Dim edited = angleRows(0)
            t150.Add(New PressTable.Row With {.Material = edited.Material, .Thickness = edited.Thickness, .DieWidth = edited.DieWidth, .DieRadius = edited.DieRadius,
                .PunchRadius = edited.PunchRadius, .Angle = edited.Angle, .Deduction = edited.Deduction + 1, .IsCustom = True})
            old.Save(oldFolder)
            Dim reloaded = PressSettings.Load(oldFolder).Find(PressBrakeMachine.Xpert150Name).Table
            Expect(reloaded.Count = PressTable.Xpert150.Where(Function(r) Math.Abs(r.Angle - 90) < 0.001).Count() + angleRows.Count, "Vanale seadistusele lisanduvad nurgaread: " & reloaded.Count)
            Expect(reloaded.Single(Function(r) SamePressKey(r, edited.Material, edited.Thickness, edited.DieWidth, edited.DieRadius, edited.PunchRadius, edited.Angle)).IsCustom,
                "Käsitsi muudetud nurgarida jääb alles")

            ' Xpert 320 pingil mõõdetud 90° proovid (kinnitatud_xpert320.csv), mille võti on pingi tabelis: BOS = mõõdetud.
            For Each m In {(3.0, 16.0, 2.0, 1.0, 4.97), (4.0, 24.0, 3.0, 3.0, 6.8), (8.0, 50.0, 5.0, 3.0, 14.77)}
                Dim sm = Setup(data, "S355MC", m.Item1, m.Item2, m.Item3, m.Item4) : sm.Machine = PressBrakeMachine.Xpert150Name
                Dim rm = BendCalculator.Calculate(New Double() {50, 100}, DimensionMode.Outer, sm)
                Expect(rm.Value.Source = BendSource.PressTable AndAlso Near(rm.Value.Deduction, m.Item5), "Mõõdetud proov S355MC " & m.Item1 & " V" & m.Item2 & ": " & rm.Value.Deduction)
            Next
        Finally
            BendRules.Active = savedRules
            PressSettings.Active = savedPress
        End Try
    End Sub

    ' Xpert 320 pingis mõõdetud read (xpert320.csv): kehtivad ainult Xpert 320-l (ka pingita seadistusel), mitte Xpert 150-l;
    ' vanale salvestatud seadistusele lisanduvad lugemisel, käsitsi muudetud rida jääb. Mõõdud on sünteetilised.
    Private Sub Xpert320Measured()
        Dim rows = PressTable.Parse(File.ReadAllText(RepoFile(Path.Combine("DxfSorter.Core", "Bending", "Press", "xpert320.csv")), Encoding.UTF8))
        Expect(rows.Count = PressTable.Xpert320.Count, "Manustatud Xpert 320 tabel ei vasta failile: " & rows.Count & " vs " & PressTable.Xpert320.Count)
        For i = 0 To rows.Count - 1
            Dim f = rows(i), e = PressTable.Xpert320(i)
            Expect(SamePressKey(e, f.Material, f.Thickness, f.DieWidth, f.DieRadius, f.PunchRadius, f.Angle) AndAlso Near(e.Deduction, f.Deduction) AndAlso f.Kind = "mõõdetud",
                "Xpert 320 rida " & (i + 1) & ": " & f.Material & " " & f.ToString() & " " & f.Deduction)
            Expect(Not PressTable.Xpert150.Any(Function(r) SamePressKey(r, f.Material, f.Thickness, f.DieWidth, f.DieRadius, f.PunchRadius, f.Angle)), "Xpert 320 rida on ka Xpert 150 tabelis: " & f.ToString())
        Next
        ' Z:-ketta andmed: t8 V80 = BySofti 15,1; 1.12.9 mõõdetud rida (19,94) ei kinnitunud ja on eemaldatud.
        Expect(Not rows.Any(Function(r) r.Material = "S355MC" AndAlso Near(r.Thickness, 8) AndAlso Near(r.DieWidth, 80)), "S355MC t8 V80 rida ei tohi Xpert 320 tabelis olla")

        Dim data = BystronicData.LoadEmbedded()
        Dim savedRules = BendRules.Active, savedPress = PressSettings.Active
        Try
            BendRules.Active = BendRules.LoadEmbedded()
            PressSettings.Active = PressSettings.CreateDefault()
            For Each f In rows
                Dim s = Setup(data, f.Material, f.Thickness, f.DieWidth, f.DieRadius, f.PunchRadius)
                Dim straight = Math.Abs(f.Angle - 90) < 0.001
                Dim parts = If(straight, Flanges(50, 90, 100), Flanges(80, f.Angle, 120))
                For Each machine In {PressBrakeMachine.Xpert320Name, ""}
                    s.Machine = machine
                    Dim r = BendCalculator.Calculate(parts, DimensionMode.Outer, s)
                    Expect(r.Bends(0).Source = BendSource.PressTable AndAlso Near(r.Bends(0).Deduction, f.Deduction) AndAlso Near(r.FlatLength, parts.Sum(Function(x) x.Length) - f.Deduction),
                        "Xpert 320 mõõdetud " & f.ToString() & " " & f.Angle & "° [" & machine & "]: " & r.Bends(0).Source.ToString() & " " & r.Bends(0).Deduction)
                Next
                s.Machine = PressBrakeMachine.Xpert150Name
                ' Xpert 150-l võib tulla pingi DIN 6935 arvutus (allikas PressTable), aga mitte Xpert 320 rida.
                Dim other = BendCalculator.Calculate(parts, DimensionMode.Outer, s).Bends(0)
                Expect(other.Source <> BendSource.PressTable OrElse other.Detail.StartsWith(PressBrakeMachine.Xpert150Name & " pingi arvutus DIN 6935", StringComparison.Ordinal),
                    "Xpert 150 ei kasuta Xpert 320 rida: " & f.ToString() & " " & other.Detail)
            Next
            ' t8 V80 + P12-R10 Xpert 320-l: BySofti tabel 15,1 nagu Z:-ketta P07/V80 detailidel (mitte 1.12.9 mõõdetud 19,94).
            Dim s90 = Setup(data, "S355MC", 8, 80, 10, 10) : s90.Machine = PressBrakeMachine.Xpert320Name
            Dim r90 = BendCalculator.Calculate(Flanges(50, 90, 100), DimensionMode.Outer, s90)
            Expect(r90.Bends(0).Source <> BendSource.PressTable AndAlso Math.Abs(r90.Bends(0).Deduction - 15.1) < 0.05,
                "S355MC t8 V80 r10 Xpert 320 = 15,1: " & r90.Bends(0).Source.ToString() & " " & r90.Bends(0).Deduction)
            ' 18.12.2026 (3. partii): S355MC t10 V80 + P07 mõõdetud rida 17,51 eemaldati (lehed olid 88,5° painded); kehtib BySofti 18,07.
            Dim s10 = Setup(data, "S355MC", 10, 80, 10, 3) : s10.Machine = PressBrakeMachine.Xpert320Name
            Dim r10 = BendCalculator.Calculate(Flanges(50, 90, 100), DimensionMode.Outer, s10)
            Expect(r10.Bends(0).Source <> BendSource.PressTable AndAlso Math.Abs(r10.Bends(0).Deduction - 18.07) < 0.005,
                "S355MC t10 V80 P07 Xpert 320 = 18,07 (BySoft): " & r10.Bends(0).Source.ToString() & " " & r10.Bends(0).Deduction)
            ' 12.12.2026 operaatori pinnalaotused: R20 mähib V50-l templi ümber (16,29, mitte lähima tööriista 14,16);
            ' BySofti tabeliga klappinud võtmed jäävad BySofti tabelisse (t6 V32 + P07 = 10,21, t5 = 9,06).
            Dim sR20 = Setup(data, "S355MC", 6, 50, 5, 20) : sR20.Machine = PressBrakeMachine.Xpert320Name
            Dim rR20 = BendCalculator.Calculate(Flanges(50, 90, 100), DimensionMode.Outer, sR20)
            Expect(rR20.Bends(0).Source = BendSource.PressTable AndAlso Near(rR20.FlatLength, 150 - 16.29), "S355MC t6 V50 R20 Xpert 320 = 16,29: " & rR20.Bends(0).Deduction)
            For Each k In {(6.0, 10.21), (5.0, 9.06)}
                Dim sk = Setup(data, "S355MC", k.Item1, 32, 4, 3) : sk.Machine = PressBrakeMachine.Xpert320Name
                Dim rk = BendCalculator.Calculate(Flanges(50, 90, 100), DimensionMode.Outer, sk)
                Expect(rk.Bends(0).Source = BendSource.TableExact AndAlso Near(rk.Bends(0).Deduction, k.Item2, 0.005), "S355MC t" & k.Item1 & " V32 P07 BySofti tabel = " & k.Item2 & ": " & rk.Bends(0).Source.ToString() & " " & rk.Bends(0).Deduction)
            Next
            ' Joonise avamisel: t8 r10 → painutajate reegli V80 + R10 (töökoja sagedasem V50 annaks täpse r10, aga painutaja võtab V80).
            Dim s355 = data.Material("S355MC")
            Dim firstChoice = BendAdvisor.RadiusChoices(data, s355, 8, 10, Nothing, Nothing, PressBrakeMachine.Xpert320Name, fromDrawing:=True).FirstOrDefault()
            Expect(firstChoice IsNot Nothing AndAlso Near(firstChoice.Die.OpeningWidth, 80) AndAlso Near(firstChoice.Punch.Radius, 10) AndAlso firstChoice.RuleOpening,
                "Joonise t8 r10 tööriistad V80 + R10: " & If(firstChoice Is Nothing, "puudub", firstChoice.Die.Name & " + " & firstChoice.Punch.Name))

            ' Salvestatud seadistus 1.12.9-st: eemaldatud mõõdetud read kustutatakse lugemisel; käsitsi muudetud ja BySofti lähterida jäävad.
            Dim oldFolder = Path.Combine(folder, "press-old-320")
            Dim old = PressSettings.CreateDefault()
            Dim t320 = old.Find(PressBrakeMachine.Xpert320Name).Table
            t320.Clear()
            t320.Add(New PressTable.Row With {.Material = "S355MC", .Thickness = 8, .DieWidth = 80, .DieRadius = 10, .PunchRadius = 10, .Angle = 90, .Deduction = 19.94, .Kind = PressTable.MeasuredKind})
            t320.Add(New PressTable.Row With {.Material = "S355MC", .Thickness = 8, .DieWidth = 50, .DieRadius = 5, .PunchRadius = 15, .Angle = 38, .Deduction = 3.82, .Kind = PressTable.MeasuredKind})
            t320.Add(New PressTable.Row With {.Material = "S355MC", .Thickness = 6, .DieWidth = 50, .DieRadius = 5, .PunchRadius = 10, .Angle = 90, .Deduction = 11.5, .Kind = PressTable.MeasuredKind, .IsCustom = True})
            t320.Add(New PressTable.Row With {.Material = "S355MC", .Thickness = 0.5, .DieWidth = 6, .DieRadius = 2, .PunchRadius = 1, .Angle = 90, .Deduction = 1.35, .Kind = "BySofti lähterida"})
            old.Save(oldFolder)
            Dim reloaded = PressSettings.Load(oldFolder).Find(PressBrakeMachine.Xpert320Name).Table
            Expect(reloaded.Count = rows.Count + 2, "Eemaldatud mõõdetud read kustutatakse salvestatud seadistusest: " & reloaded.Count)
            Expect(Not reloaded.Any(Function(r) SamePressKey(r, "S355MC", 8, 80, 10, 10, 90)), "1.12.9 V80+R10 rida (19,94) kustutati")
            Expect(reloaded.Any(Function(r) r.IsCustom AndAlso SamePressKey(r, "S355MC", 6, 50, 5, 10, 90)), "Käsitsi muudetud Xpert 320 rida jääb alles")

            ' Käsitsi lisatud rida käib kõigest muust üle: tulemus ütleb selle välja ja näitab, mida tabel annaks.
            Dim handFolder = Path.Combine(folder, "press-hand-320")
            Dim hand = PressSettings.CreateDefault()
            Dim handRow As New PressTable.Row With {.Material = "S355MC", .Thickness = 6, .DieWidth = 50, .DieRadius = 5,
                .PunchRadius = 10, .Angle = 90, .Deduction = 19.5, .IsCustom = True}
            Dim handProfile = hand.Find(PressBrakeMachine.Xpert320Name)
            handProfile.Table.Add(handRow)
            PressSettings.Active = hand
            Dim handSetup = Setup(data, "S355MC", 6, 50, 5, 10)
            handSetup.Machine = PressBrakeMachine.Xpert320Name
            Dim tableOnly = BendCalculator.TableDeduction(New BendSetup With {.Material = handSetup.Material, .Thickness = 6,
                .Die = handSetup.Die, .Punch = handSetup.Punch, .Machine = PressBrakeMachine.Xpert150Name}, New List(Of String)())
            Dim handResult = BendCalculator.Calculate(Flanges(50, 90, 100), DimensionMode.Outer, handSetup)
            Dim handWarning = handResult.Warnings.FirstOrDefault(Function(w) w.Contains("käsitsi lisatud"))
            Expect(Near(handResult.Bends(0).Deduction, 19.5) AndAlso handWarning IsNot Nothing AndAlso
                handWarning.Contains(tableOnly.Deduction.ToString("0.##", CultureInfo.CurrentCulture)) AndAlso handWarning.Contains("Taasta algsed read"),
                "Käsitsi lisatud rida hoiatab ja näitab tabeli väärtust: " & If(handWarning, "hoiatus puudub"))
            ' Sisse ehitatud rida ei hoiata.
            PressSettings.Active = PressSettings.CreateDefault()
            Expect(Not BendCalculator.Calculate(Flanges(50, 90, 100), DimensionMode.Outer, handSetup).Warnings.Any(Function(w) w.Contains("käsitsi lisatud")),
                "Ilma käsitsi lisatud reata hoiatust ei tule")
            ' Taasta algsed read: käsitsi lisatud ja BySoftist kopeeritud read kaovad, sisse ehitatud read jäävad.
            handProfile.Table.Add(New PressTable.Row With {.Material = "DC01", .Thickness = 3, .DieWidth = 16, .DieRadius = 2,
                .PunchRadius = 1, .Angle = 90, .Deduction = 4.5, .Kind = "BySofti lähterida"})
            Dim handCount = handProfile.CustomRowCount()
            Dim removedRows = handProfile.RestoreBuiltInRows()
            Expect(handCount = 2 AndAlso removedRows = 2 AndAlso handProfile.Table.Count = PressTable.Xpert320.Count AndAlso
                Not handProfile.Table.Any(Function(r) r.IsCustom), "Taasta algsed read eemaldab käsitsi lisatud read: " & handCount & "/" & removedRows & "/" & handProfile.Table.Count)
            Dim handXpert150 = hand.Find(PressBrakeMachine.Xpert150Name)
            Expect(handXpert150.CustomRowCount() = 0 AndAlso handXpert150.RestoreBuiltInRows() = 0 AndAlso handXpert150.Table.Count = PressTable.Xpert150.Count,
                "Puutumata Xpert 150 tabelis ei ole käsitsi lisatud ridu: " & handXpert150.Table.Count)
            hand.Save(handFolder)
        Finally
            BendRules.Active = savedRules
            PressSettings.Active = savedPress
        End Try
    End Sub

    Private Function SamePressKey(r As PressTable.Row, material As String, t As Double, v As Double, rd As Double, rp As Double, angle As Double) As Boolean
        Return String.Equals(r.Material, material, StringComparison.OrdinalIgnoreCase) AndAlso Near(r.Thickness, t) AndAlso Near(r.DieWidth, v) AndAlso
            Near(r.DieRadius, rd) AndAlso Near(r.PunchRadius, rp) AndAlso Near(r.Angle, angle)
    End Function

    ' Repo fail (Checks töötab bin\…\ kaustast või repo juurest).
    Private Function RepoFile(relative As String) As String
        Dim dir = New DirectoryInfo(AppContext.BaseDirectory)
        While dir IsNot Nothing
            Dim candidate = Path.Combine(dir.FullName, relative)
            If File.Exists(candidate) Then Return candidate
            dir = dir.Parent
        End While
        Dim fromCwd = Path.Combine(Directory.GetCurrentDirectory(), relative)
        If File.Exists(fromCwd) Then Return fromCwd
        Throw New Exception("Repo faili ei leitud: " & relative)
    End Function

    Private Sub MeasuredSymmetricU()
        Dim data = BystronicData.LoadEmbedded()
        Dim die = data.Dies.First(Function(tool) tool.Name.Trim() = "V16-30 H105")
        Dim punch = data.Punches.First(Function(tool) tool.Name.Trim() = "P05R-155")
        Dim setup As New BendSetup With {.Material = data.Material("S355MC"), .Thickness = 3, .Die = die, .Punch = punch, .Machine = PressBrakeMachine.Xpert150Name}
        Dim symmetric = Flanges(24, 90, 83, 90, 24)
        Dim saved = BendRules.Active
        Try
            BendRules.Active = BendRules.LoadEmbedded()
            Dim measured = BendCalculator.Calculate(symmetric, DimensionMode.Outer, setup)
            Expect(Near(measured.FlatLength, 121.06) AndAlso measured.Bends.All(Function(b) b.Source = BendSource.WorkshopProfile AndAlso Near(b.Deduction, 4.97)) AndAlso
                measured.TableValues.All(Function(b) b.Source = BendSource.PressTable AndAlso Near(b.Deduction, 4.97)), "Sümmeetriline U: mõõdetud mahaarvamine ja Xpert 150 pingi tabeli väärtus")
            For Each different In New List(Of BendFlange)() {Flanges(24, 89, 83, 90, 24), Flanges(24, -90, 83, 90, 24),
                Flanges(24, 90, 83, 90, 25), Flanges(24, 90, 23, 90, 24), Flanges(24, 90, 83)}
                Expect(BendCalculator.Calculate(different, DimensionMode.Outer, setup).Bends.All(Function(b) b.Source <> BendSource.WorkshopProfile),
                    "U-profiili kinnitus ei kehti teise kujuga profiilile")
            Next
            setup.Machine = "Xpert 320"
            Expect(BendCalculator.Calculate(symmetric, DimensionMode.Outer, setup).Bends.All(Function(b) b.Source <> BendSource.WorkshopProfile),
                "U-profiili kinnitus ei kehti Xpert 320-le")
            setup.Machine = PressBrakeMachine.Xpert150Name
            setup.Die = data.Dies.First(Function(tool) tool.Name.Trim() = "V16-30 H155")
            Expect(BendCalculator.Calculate(symmetric, DimensionMode.Outer, setup).Bends.All(Function(b) b.Source <> BendSource.WorkshopProfile),
                "U-profiili kinnitus ei kehti sama avaga teisele matriitsile")
            setup.Die = die
            Dim verified As New VerifiedBends
            verified.Records.Add(New VerifiedRecord With {.Machine = setup.Machine, .Material = setup.Material.Name, .Thickness = setup.Thickness,
                .DieName = die.Name, .DieWidth = die.OpeningWidth, .DieRadius = die.OpeningRadius, .PunchName = punch.Name, .PunchRadius = punch.Radius,
                .Mode = DimensionMode.Outer, .Segments = {24.0, 83.0, 24.0}, .Angles = {90.0, 90.0}, .FlatLength = 121.4})
            Dim locallyMeasured = BendCalculator.Calculate(symmetric, DimensionMode.Outer, setup, verified)
            Expect(Near(locallyMeasured.FlatLength, 121.4) AndAlso locallyMeasured.Bends.All(Function(b) b.Source = BendSource.VerifiedPart),
                "Sama detaili kohalik kinnitus on U-profiili mõõdetud reeglist eespool")
        Finally
            BendRules.Active = saved
        End Try
    End Sub

    ' Operaatorite lehtede tööriistavalik (operaatori_tooriistad.csv, 1.13.31): soovitus peab andma sama matriitsi mis lehtedel.
    Private Sub OperatorTools()
        Dim data = BystronicData.LoadEmbedded()
        Dim sheets = OperatorToolStats.LoadEmbedded()
        Expect(sheets.Entries.Count >= 50 AndAlso sheets.Problems.Count = 0, "Operaatori valikud: ridu " & sheets.Entries.Count.ToString() & ", vigu " & sheets.Problems.Count.ToString())
        Expect(OperatorToolStats.CodeMatches("V10", "V10-30") AndAlso OperatorToolStats.CodeMatches("V10", "V10S-30") AndAlso OperatorToolStats.CodeMatches("V10", "V10 Suur") AndAlso
               Not OperatorToolStats.CodeMatches("V10", "V100-80") AndAlso OperatorToolStats.CodeMatches("P05", "P05SR-175") AndAlso OperatorToolStats.CodeMatches("P05", "P05R-250 - BY10032") AndAlso
               Not OperatorToolStats.CodeMatches("P05", "P07R-175") AndAlso Not OperatorToolStats.CodeMatches("", "V10-30"), "Operaatori valikud: lühinime võrdlus")
        ' 1.13.32: lühinimi raadiusega sobib ainult selle raadiusega templile; ilma raadiuseta sobib kogu perele nagu enne.
        Expect(OperatorToolStats.CodeMatches("P12-R10", "P12SR-110-R10") AndAlso Not OperatorToolStats.CodeMatches("P12-R10", "P12R-110-R05") AndAlso
               OperatorToolStats.CodeMatches("P10-R20", "P10SR-130-R20") AndAlso Not OperatorToolStats.CodeMatches("P10-R20", "P10SR-130-R15") AndAlso
               Not OperatorToolStats.CodeMatches("P10-R20", "P10SR-130-R53") AndAlso Not OperatorToolStats.CodeMatches("P10-R2", "P10SR-130-R20") AndAlso
               OperatorToolStats.CodeMatches("p12-r05", "P12R-110-R05") AndAlso Not OperatorToolStats.CodeMatches("P12-R10", "P07R-175") AndAlso
               OperatorToolStats.CodeMatches("P10", "P10SR-130-R15") AndAlso OperatorToolStats.CodeMatches("P10", "P10SR-130-R53") AndAlso
               OperatorToolStats.CodeMatches("P12", "P12R-110-R05") AndAlso OperatorToolStats.CodeMatches("P12", "P12SR-110-R10") AndAlso
               OperatorToolStats.CodeMatches("V16-85", "V16-85 H105") AndAlso Not OperatorToolStats.CodeMatches("V16-85", "V16-30"), "Operaatori valikud: lühinimi raadiusega")
        Dim bad = OperatorToolStats.Parse("S355;x;V10;P05;3" & vbLf & "S355;2;;P05;3" & vbLf & "S355;2;V10;P05;0" & vbLf & "S355;2;V10;P05;4")
        Expect(bad.Entries.Count = 1 AndAlso bad.Problems.Count = 3, "Operaatori valikud: vigased read")
        Dim s355 = data.Material("S355MC"), inox = data.Material("1.4301"), alu = data.Material("AW5754"), dc01 = data.Material("DC01")
        Dim die = Function(name As String) data.Dies.First(Function(d) d.Name.Trim() = name)
        ' S355 on statistikas pere "kõrgtugev" (BySofti arhiivis ainult t8): operaatori lehed annavad t5/t6 → V32, mitte reegli V50.
        Expect(sheets.DieShare(s355, 6, die("V32-85")) > 60 AndAlso sheets.DieShare(s355, 6, die("V50-60")) > 0 AndAlso sheets.DieShare(s355, 6, die("V16-85")) = 0, "Operaatori valikud: S355 t6 V32")
        ' Alla kolme detaili ei arvestata (S355 t12 = 1 detail); puuduv paksus = 0.
        Expect(sheets.PartCount(s355, 12) = 1 AndAlso sheets.DieShare(s355, 12, die("V80-80")) = 0 AndAlso sheets.DieShare(s355, 7, die("V50-60")) = 0, "Operaatori valikud: alla 3 detaili ei loe")
        ' Nime read (S355) on eraldi pere ridadest (teras): DC01 t3 kasutab pere ridu.
        Expect(sheets.PartCount(dc01, 3) = 20 AndAlso sheets.PartCount(s355, 3) = 7, "Operaatori valikud: nimi enne peret")
        ' 1.13.32: sisseehitatud read, kus leht ütles raadiuse (V50 + R20, V32 + R10, t10 V80 + P12SR-R10): paari osakaal ainult selle templiga.
        Dim punchNamed = Function(name As String) data.Punches.First(Function(p) p.Name.Trim() = name)
        Expect(sheets.PairShare(s355, 6, die("V50-60"), punchNamed("P10SR-130-R20")) > 0 AndAlso sheets.PairShare(s355, 6, die("V50-60"), punchNamed("P10SR-130-R15")) = 0 AndAlso
               sheets.PairShare(s355, 6, die("V50-60"), punchNamed("P10SR-130-R53")) = 0 AndAlso
               sheets.PairShare(s355, 10, die("V80-80"), punchNamed("P12SR-110-R10")) > 0 AndAlso sheets.PairShare(s355, 10, die("V80-80"), punchNamed("P12R-110-R05")) = 0 AndAlso
               sheets.PairShare(s355, 5, die("V32-85"), punchNamed("P12SR-110-R10")) > 0 AndAlso sheets.PairShare(s355, 5, die("V32-85"), punchNamed("P12R-110-R05")) = 0 AndAlso
               sheets.PairShare(inox, 5, die("V32-85"), punchNamed("P12SR-110-R10")) > 0 AndAlso sheets.PairShare(inox, 5, die("V32-85"), punchNamed("P12R-110-R05")) = 0,
               "Operaatori valikud: raadiusega read sobivad ainult selle templiga")
        ' Ebamäärased read (raadius lehel teadmata) sobivad endiselt kogu perele.
        Expect(sheets.PairShare(inox, 8, die("V50-60"), punchNamed("P12R-110-R05")) > 0 AndAlso
               Near(sheets.PairShare(inox, 8, die("V50-60"), punchNamed("P12R-110-R05")), sheets.PairShare(inox, 8, die("V50-60"), punchNamed("P12SR-110-R10"))),
               "Operaatori valikud: raadiuseta P12 sobib mõlemale")
        Dim first = Function(material As BendMaterial, thickness As Double) BendAdvisor.Suggest(data, material, thickness, Flanges(120, 90, 120), DimensionMode.Outer, 500, 4, PressBrakeMachine.Xpert320Name).FirstOrDefault()
        For Each expected In {(s355, 2.0, "V10"), (s355, 3.0, "V16"), (s355, 5.0, "V32"), (s355, 6.0, "V32"), (s355, 8.0, "V80"), (s355, 10.0, "V80"),
                              (inox, 1.5, "V06"), (inox, 3.0, "V16"), (inox, 6.0, "V32"), (inox, 8.0, "V50"), (alu, 4.0, "V32"), (dc01, 2.0, "V10")}
            Dim pick = first(expected.Item1, expected.Item2)
            Expect(pick IsNot Nothing AndAlso OperatorToolStats.CodeMatches(expected.Item3, pick.Die.Name) AndAlso pick.OperatorDieShare > 0 AndAlso pick.Note.Contains("operaatori lehtedel"),
                   "Operaatori valikud: " & expected.Item1.Name & " t" & expected.Item2.ToString(CultureInfo.InvariantCulture) & " peab olema " & expected.Item3 & ", on " & If(pick Is Nothing, "-", pick.Die.Name.Trim() & " / " & pick.Note))
        Next
        ' Kasutaja fail asendab sisseehitatud read.
        Dim user = Path.Combine(Path.GetTempPath(), "lm-operaator-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(user)
        Try
            File.WriteAllText(Path.Combine(user, OperatorToolStats.FileName), "materjal;paksus;matriits;tempel;detaile" & vbLf & "S355;6;V50;P07;9" & vbLf, New UTF8Encoding(False))
            Dim custom = OperatorToolStats.LoadDefault(user)
            Expect(custom.Entries.Count = 1 AndAlso Near(custom.DieShare(s355, 6, die("V50-60")), 100), "Operaatori valikud: kasutaja fail")
        Finally
            Directory.Delete(user, True)
        End Try
    End Sub

    Private Sub ShopRules()
        Dim data = BystronicData.LoadEmbedded()
        Dim shop = ShopToolStats.LoadEmbedded()
        Expect(shop.Entries.Count > 100 AndAlso shop.Problems.Count = 0, "Statistika: ridu " & shop.Entries.Count.ToString() & ", vigu " & shop.Problems.Count.ToString())
        Dim invalidStats = ShopToolStats.Parse("teras;NaN;12;V16;P;35" & vbLf & "teras;3;0;V16;P;35" & vbLf & "teras;3;12;V16;P;101")
        Expect(invalidStats.Entries.Count = 0 AndAlso invalidStats.Problems.Count = 3, "Statistika vajab lõplikke ja mõistlikke väärtusi")
        Dim dc01 = data.Material("DC01"), s355 = data.Material("S355MC")
        Expect(ShopToolStats.Family("DC01") = "teras" AndAlso ShopToolStats.Family("1.4301") = "roostevaba" AndAlso ShopToolStats.Family("AW5754") = "alumiinium" AndAlso ShopToolStats.Family("S355MC") = "kõrgtugev" AndAlso ShopToolStats.Family("DX51D") = "tsingitud", "Materjalipere")
        Expect(ShopToolStats.ToolKey("V16-85 - BY20132") = "V16-85" AndAlso ShopToolStats.ToolKey(" V50-60  ") = "V50-60", "Tööriista nimi võrdluseks")
        Dim v16 = data.Dies.First(Function(d) d.Name.Trim() = "V16-85"), v24 = data.Dies.First(Function(d) d.Name.Trim() = "V24-85")
        Expect(shop.DieShare(dc01, 2, v16) >= 57 AndAlso shop.DieShare(dc01, 3, v16) > shop.DieShare(dc01, 3, v24), "Statistika: 2–3 mm teras V16-85 (" & shop.DieShare(dc01, 2, v16).ToString(CultureInfo.InvariantCulture) & " %)")
        Expect(Near(ShopToolStats.PreferredOpening(2), 16) AndAlso Near(ShopToolStats.PreferredOpening(3), 18) AndAlso Near(ShopToolStats.PreferredOpening(6), 36), "Siht-V: 8 × t, alates 3 mm 6 × t")
        ' 3 mm teras: töökoja peamine matriits V16-85 on esimene (reegel 8 × t andis V24) ja märkusel on osakaal.
        Dim three = BendAdvisor.Suggest(data, dc01, 3, Flanges(60, 90, 60), DimensionMode.Outer, 1000)
        Expect(three.Count > 0 AndAlso three(0).Die.Name.Trim() = "V16-85" AndAlso three(0).ShopDieShare > 0 AndAlso three(0).Note.StartsWith("töökojas "), "Soovitus 3 mm: " & If(three.Count = 0, "-", three(0).Die.Name & " / " & three(0).Note))
        For i = 1 To three.Count - 1
            Expect(three(i - 1).ShopDieShare >= three(i).ShopDieShare - 0.001, "Soovitus: töökoja osakaal järjestab")
        Next
        ' Statistikata paksus (7 mm): osakaalu ei ole, järjestus jääb tabeli ja siht-V järgi.
        Dim seven = BendAdvisor.Suggest(data, dc01, 7, Flanges(80, 90, 80), DimensionMode.Outer, 500)
        Expect(seven.All(Function(s) s.ShopDieShare = 0 AndAlso Not s.Note.StartsWith("töökojas")), "Soovitus 7 mm: statistikat pole")
        ' Raadiuse järgi: võrdse raadiuse korral eelistatakse töökoja matriitsi.
        Dim byRadius = BendAdvisor.ForRadius(data, dc01, 3, 30, Nothing, Nothing)
        Expect(byRadius IsNot Nothing AndAlso byRadius.ShopDieShare >= 0, "Raadius statistikaga")

        ' Sisse ehitatud reeglid (Painutus INFO).
        Dim rules = BendRules.LoadEmbedded()
        Expect(rules.Problems.Count = 0 AndAlso rules.Rules.Count >= 30, "Reeglid: " & rules.Rules.Count.ToString() & " / " & String.Join(" | ", rules.Problems))
        Dim r3 = rules.OpeningRange(dc01, 3)
        Expect(r3.HasValue AndAlso Near(r3.Value.Min, 16) AndAlso Near(r3.Value.Optimal, 24) AndAlso Near(r3.Value.Max, 32), "V-vahemik 3 mm")
        Dim r25 = rules.OpeningRange(dc01, 2.5)
        Expect(r25.HasValue AndAlso Near(r25.Value.Min, 10) AndAlso Near(r25.Value.Max, 32), "V-vahemik 2,5 mm (ümbritsevad read)")
        Expect(Not rules.OpeningRange(dc01, 25).HasValue AndAlso Near(rules.MinOuterFlange(dc01, 3), 12) AndAlso Double.IsNaN(rules.MinOuterFlange(dc01, 0.3)), "V-vahemik ja äär tabelist väljas")
        Expect(BendRules.ToolMatches("V32", "V32-85") AndAlso BendRules.ToolMatches("v32-85", "V32-85 H155") AndAlso Not BendRules.ToolMatches("V3", "V32-85") AndAlso BendRules.ToolMatches("P04R-H250", "P04R-H250 - BY10040"), "Tööriista sobitus")
        Dim scoped = BendRules.Parse("V;;3;;;;16;24;32;" & vbLf & "V;;3;;;Xpert 150;10;12;16;" & vbLf &
            "aar;;3;;;;8;12;;" & vbLf & "aar;;3;;;Xpert 150;6;8;;" & vbLf &
            "pink_max;;;;;Xpert 150;3000;;;" & vbLf & "pink_max;DC01;;;;Xpert 150;2000;;;" & vbLf & "pink_max;;;;;Xpert 320;Infinity;;;")
        Dim standardOpening = scoped.OpeningRange(dc01, 3, "Xpert 320")
        Dim scopedOpening = scoped.OpeningRange(dc01, 3, "Xpert 150")
        Expect(scoped.Problems.Count = 1 AndAlso standardOpening.HasValue AndAlso standardOpening.Value.Optimal = 24 AndAlso
            scopedOpening.HasValue AndAlso scopedOpening.Value.Optimal = 12 AndAlso scoped.MinOuterFlange(dc01, 3, "Xpert 150") = 8 AndAlso
            scoped.MinOuterFlange(dc01, 3, "Xpert 320") = 12, "Pingi järgi määratud V- ja ääremõõdud")
        ' Reegel saab pingi tööpikkust ainult vähendada (Xpert 150 profiil 3100 → reegel 3000); suurem reegel ei laienda.
        Dim looser = BendRules.Parse("pink_max;;;;;Xpert 150;4500;;;")
        Expect(scoped.EffectiveLengthLimit("Xpert 150").GetValueOrDefault() = 3000 AndAlso scoped.EffectiveLengthLimit("").GetValueOrDefault() = 4100 AndAlso
            looser.EffectiveLengthLimit("Xpert 150").GetValueOrDefault() = PressBrakeMachine.Xpert150WorkingLength,
            "Üldine tööpikkus on pingipõhine; materjalireegel ei muuda teiste materjalide tööpikkust")
        Dim saved = BendRules.Active
        Try
            BendRules.Active = rules
            Dim die32 = data.Dies.First(Function(d) d.Name.Trim() = "V32-85")
            Dim p10 = data.Punches.First(Function(p) p.Name.Trim() = "P12SR-110-R10"), p05 = data.Punches.First(Function(p) p.Name.Trim() = "P12R-110-R05")
            ' Keelatud paar: punane märk; soovitus seda ei paku.
            Dim forbidden As New BendSetup With {.Material = dc01, .Thickness = 6, .Die = die32, .Punch = p10}
            Dim fv = BendCalculator.CheckMachine(BendCalculator.Calculate(Flanges(100, 90, 100), DimensionMode.Outer, forbidden), forbidden, 500)
            Expect(Not fv.CanBend AndAlso fv.Problems.Any(Function(p) p.Contains("ei sobi kokku")), "Keelatud paar: " & String.Join(" | ", fv.Problems))
            Expect(Not BendAdvisor.Suggest(data, dc01, 6, Flanges(100, 90, 100), DimensionMode.Outer, 500, 50).Any(Function(s) s.Die Is die32 AndAlso s.Punch Is p10), "Soovitus ei paku keelatud paari (reegel)")
            Dim forbiddenFlat = BendCalculator.Calculate(Flanges(100, 90, 100), DimensionMode.Outer, forbidden)
            Expect(BendProtocol.Rows(forbiddenFlat, forbidden, 500).All(Function(r) Not r.Allowed), "Protokoll järgib keelatud paari reeglit")
            Dim radiusChoice = BendAdvisor.ForRadius(data, dc01, 6, forbiddenFlat.InnerRadius, die32, p10, "Xpert 150")
            Expect(radiusChoice IsNot Nothing AndAlso Not (radiusChoice.Die Is die32 AndAlso radiusChoice.Punch Is p10), "Raadiuse järgi valik ei jäta keelatud paari")
            ' Kahtlane paar: märkus, painutada saab.
            Dim doubtful As New BendSetup With {.Material = dc01, .Thickness = 5, .Die = die32, .Punch = p05}
            Dim dv = BendCalculator.CheckMachine(BendCalculator.Calculate(Flanges(100, 90, 100), DimensionMode.Outer, doubtful), doubtful, 500)
            Expect(dv.CanBend AndAlso Not dv.IsComplete AndAlso dv.Notes.Any(Function(n) n.Contains("kahtlane")), "Kahtlane paar: " & String.Join(" | ", dv.Notes))
            ' PL-parandus: märkus, arvutus ei muutu.
            Dim p04 = data.Punches.First(Function(p) p.Name.StartsWith("P04R-H250")), v80 = data.Dies.First(Function(d) d.Name.Trim() = "V80-80")
            Dim corrected As New BendSetup With {.Material = s355, .Thickness = 10, .Die = v80, .Punch = p04}
            Dim cr = BendCalculator.Calculate(Flanges(150, 90, 300, 90, 150), DimensionMode.Outer, corrected)
            Dim cv = BendCalculator.CheckMachine(cr, corrected, 500)
            Expect(cv.Notes.Any(Function(n) n.Contains("PL-parandus") AndAlso n.Contains("11")), "PL-parandus: " & String.Join(" | ", cv.Notes))
            ' Lühike äär ja V väljaspool vahemikku.
            Dim shortSetup As New BendSetup With {.Material = dc01, .Thickness = 3, .Die = data.Dies.First(Function(d) d.Name.Trim() = "V50-60"), .Punch = data.Punches.First(Function(p) p.Name.Trim() = "P07R-175")}
            Dim sv = BendCalculator.CheckMachine(BendCalculator.Calculate(Flanges(40, 90, 100), DimensionMode.Outer, shortSetup), shortSetup, 500)
            Expect(sv.Notes.Any(Function(n) n.Contains("max V32")), "V üle maksimumi: " & String.Join(" | ", sv.Notes))
            Dim okSetup As New BendSetup With {.Material = dc01, .Thickness = 3, .Die = v16, .Punch = data.Punches.First(Function(p) p.Name.Trim() = "P05SR-175")}
            Dim ov = BendCalculator.CheckMachine(BendCalculator.Calculate(Flanges(10, 90, 100), DimensionMode.Outer, okSetup), okSetup, 500)
            Expect(ov.Notes.Any(Function(n) n.Contains("lühim äär")) AndAlso Not ov.Notes.Any(Function(n) n.Contains("max V") OrElse n.Contains("min V")), "Lühike äär: " & String.Join(" | ", ov.Notes))
            ' Xpert 320: pikk U-profiil laia sisemõõduga → poolitada; Xpert 150 valitud → reegel ei kehti.
            Dim wide As New BendSetup With {.Material = dc01, .Thickness = 3, .Die = v16, .Punch = okSetup.Punch, .Machine = "Xpert 320"}
            Dim wideResult = BendCalculator.Calculate(Flanges(100, 90, 500, 90, 100), DimensionMode.Outer, wide)
            Dim split = BendCalculator.CheckMachine(wideResult, wide, 3800)
            Expect(Not split.CanBend AndAlso split.Problems.Any(Function(n) n.Contains("poolitada")), "Xpert 320 poolitamise nõue blokeerib")
            wide.Machine = "Xpert 150"
            Expect(Not BendCalculator.CheckMachine(wideResult, wide, 3800).Problems.Any(Function(n) n.Contains("poolitada")), "Xpert 150: pingi reegel ei kehti")
            Dim deep As New BendSetup With {.Material = dc01, .Thickness = 3, .Die = v16, .Punch = okSetup.Punch}
            Expect(BendCalculator.CheckMachine(BendCalculator.Calculate(Flanges(1200, 90, 1200), DimensionMode.Outer, deep), deep, 500).Notes.Any(Function(n) n.Contains("piirajad")), "Sisesügavus üle piirajate")
            BendRules.Active = scoped
            wide.Machine = "Xpert 150"
            Expect(scoped.Check(wide, wideResult, 2100, checkGeneralLength:=False).Any(Function(f) f.Blocking AndAlso f.Rule.Material = "DC01"),
                "Materjalile kehtiv tööpikkuse piir kehtib ka koos pingi üldise piiriga")
            wide.Material = s355
            Expect(Not scoped.Check(wide, wideResult, 2100, checkGeneralLength:=False).Any(Function(f) f.Blocking),
                "Teise materjali tööpikkuse reegel ei kehti")
        Finally
            BendRules.Active = saved
        End Try

        ' Kasutaja fail: vigased read → hoiatused; failis olev tüüp asendab sisse ehitatud, puuduvad tüübid jäävad.
        Dim user = Path.Combine(folder, "reeglid-kasutaja")
        Dim sharedDir = Path.Combine(folder, "reeglid-yhine")
        Directory.CreateDirectory(user)
        Directory.CreateDirectory(sharedDir)
        Expect(BendRules.FindFile(user) = "" AndAlso BendRules.LoadDefault(user).Origin = "programmi sisse ehitatud", "Reeglifaili pole: sisse ehitatud")
        File.WriteAllText(Path.Combine(sharedDir, BendRules.FileName), BendRules.Header & vbLf & "# märkus" & vbLf & "V;;3;;;;V20;V24;V40;" & vbLf & "jama;;;;;;;;;" & vbLf & "V;;abc;;;;1;2;3;" & vbLf & "keelatud;;6;V32;;;;;;" & vbLf & "aar;;3;;;;9,5;14;;" & vbLf, New UTF8Encoding(False))
        File.WriteAllText(Path.Combine(user, BendRules.LocationFileName), "# ühine kaust" & vbLf & """" & sharedDir & """" & vbLf, New UTF8Encoding(False))
        Expect(BendRules.FindFile(user) = Path.Combine(sharedDir, BendRules.FileName), "reeglite_asukoht.txt → kaust")
        Dim loaded = BendRules.LoadDefault(user)
        Dim lr = loaded.OpeningRange(dc01, 3)
        Expect(loaded.Problems.Count = 3 AndAlso lr.HasValue AndAlso Near(lr.Value.Min, 20) AndAlso Near(lr.Value.Max, 40) AndAlso Not loaded.OpeningRange(dc01, 6).HasValue AndAlso
            Near(loaded.MinOuterFlange(dc01, 3), 14) AndAlso loaded.Rules.Any(Function(r) r.Kind = BendRuleKind.Forbidden) AndAlso loaded.Rules.Any(Function(r) r.Kind = BendRuleKind.MachineMax),
            "Kasutaja fail: vigu " & loaded.Problems.Count.ToString() & " (" & String.Join(" | ", loaded.Problems) & ")")
        File.WriteAllText(Path.Combine(user, BendRules.LocationFileName), Path.Combine(folder, "puudub", BendRules.FileName), New UTF8Encoding(False))
        Dim missing = BendRules.LoadDefault(user)
        Expect(missing.Origin = "programmi sisse ehitatud" AndAlso missing.Problems.Count = 1 AndAlso missing.Rules.Count = rules.Rules.Count, "Puuduv ühine fail: sisse ehitatud + hoiatus")
        File.WriteAllText(Path.Combine(user, BendRules.FileName), "keelatud;;6;V32-85;P12SR-110-R10;;;;;" & vbLf, New UTF8Encoding(False))
        Expect(BendRules.FindFile(user) = Path.Combine(user, BendRules.FileName) AndAlso BendRules.LoadDefault(user).Rules.Where(Function(r) r.Kind = BendRuleKind.Forbidden).Count() = 1, "Kasutaja kausta fail on eelistatud")
        File.WriteAllText(Path.Combine(user, ShopToolStats.FileName), "materjalipere;paksus;painded;matriits;tempel;osakaal" & vbLf & "teras;3;10;V24-85;P05SR-175;80" & vbLf, New UTF8Encoding(False))
        Dim customShop = ShopToolStats.LoadDefault(user)
        Expect(customShop.Entries.Count = 1 AndAlso Near(customShop.DieShare(dc01, 3, v24), 80), "Kasutaja statistika")
    End Sub

    Private Sub DrawingProfile()
        Dim segments = SideView(New Double() {23, 36, 22}, New Double() {90, 90}, New Boolean() {True, False}, 2, 2, 100, 50)
        segments.AddRange(SideView(New Double() {23, 36, 22}, New Double() {90, 90}, New Boolean() {True, False}, 2, 2, 400, 50, True))
        ' Müra: telgjoon, ava serv läbi lehe paksuse ja pealtvaate nurk kahe sama keskpunktiga kaarega (ei ole lehe ots).
        segments.Add(DrawSegment.Line(90, 51, 140, 51))
        segments.Add(DrawSegment.Line(110, 50, 110, 52))
        segments.Add(DrawSegment.Arc(300, 300, 2, 0, Math.PI / 2))
        segments.Add(DrawSegment.Arc(300, 300, 4, 0, Math.PI / 2))
        segments.Add(DrawSegment.Line(302, 300, 302, 250)) : segments.Add(DrawSegment.Line(304, 300, 304, 240))
        segments.Add(DrawSegment.Line(300, 302, 260, 302)) : segments.Add(DrawSegment.Line(300, 304, 250, 304))
        Dim found = BendProfileDetector.Detect(segments)
        Expect(found.Count = 1, "Jooniselt peab leidma ühe profiili (peegelvaade = sama), leiti " & found.Count.ToString() & ": " & String.Join(" | ", found.Select(Function(p) p.Describe())))
        Dim z = found(0)
        Dim lengths = z.Flanges.Select(Function(f) f.Length).ToArray()
        Expect(z.Certain AndAlso Near(z.Thickness, 2) AndAlso lengths.Length = 3 AndAlso Near(lengths(1), 44) AndAlso ((Near(lengths(0), 27) AndAlso Near(lengths(2), 26)) OrElse (Near(lengths(0), 26) AndAlso Near(lengths(2), 27))) AndAlso Near(z.Flanges(0).BendAngle, 90) AndAlso Near(z.Flanges(1).BendAngle, 90) AndAlso z.Flanges(0).Up <> z.Flanges(1).Up AndAlso Near(z.InnerRadii(0), 2), "Joonise Z-profiil: " & z.Describe())
        ' Sama profiil annab BendCalculator-is sama pinnalaotuse kui käsitsi sisestatud 27/44/26.
        Dim data = BystronicData.LoadEmbedded()
        Dim setup As New BendSetup With {.Material = data.Material("1.4301"), .Thickness = 2, .Die = data.Dies.First(Function(d) d.Name.Trim() = "V16-30"), .Punch = data.Punches.First(Function(p) p.Name.StartsWith("P05R-155"))}
        Dim fromDrawing = BendCalculator.Calculate(z.Flanges, DimensionMode.Outer, setup).FlatLength
        Dim typed = BendCalculator.Calculate(Flanges(27, 90, 44, -90, 26), DimensionMode.Outer, setup).FlatLength
        Expect(Near(fromDrawing, typed, 0.001) AndAlso fromDrawing > 85 AndAlso fromDrawing < 95, $"Joonise profiili pinnalaotus {fromDrawing} vs käsitsi {typed}")
        ' 60° paine ja ainult pealtvaate nurk (ebakindel) ning tühi joonis.
        Dim angled = BendProfileDetector.Detect(SideView(New Double() {30, 40}, New Double() {60}, New Boolean() {True}, 3, 4, 0, 0))
        Expect(angled.Count = 1 AndAlso Near(angled(0).Flanges(0).BendAngle, 60) AndAlso Near(angled(0).Thickness, 4) AndAlso Near(angled(0).Flanges(0).Length, 30 + 7 * Math.Tan(Math.PI / 6), 0.001), "Joonise 60° profiil")
        Dim cornerOnly = BendProfileDetector.Detect(New DrawSegment() {DrawSegment.Arc(0, 0, 2, 0, Math.PI / 2), DrawSegment.Arc(0, 0, 4, 0, Math.PI / 2), DrawSegment.Line(2, 0, 2, -50), DrawSegment.Line(4, 0, 4, -60), DrawSegment.Line(0, 2, -40, 2), DrawSegment.Line(0, 4, -50, 4)})
        Expect(cornerOnly.Count = 1 AndAlso Not cornerOnly(0).Certain AndAlso cornerOnly(0).Warnings.Count > 0, "Joonise ebakindel profiil saab hoiatuse")
        Expect(BendProfileDetector.Detect(New DrawSegment() {DrawSegment.Line(0, 0, 10, 0)}).Count = 0 AndAlso BendProfileDetector.Detect(Nothing).Count = 0, "Joonis ilma profiilita")
        ' PDF-i otsalõike joon joone paksuse võrra pindade otstest eemal (t8: 0,1 mm) on endiselt kinnine ots; 1 mm eemal ei ole.
        For Each shift In {(0.1, True), (1.0, False)}
            Dim capped = SideView(New Double() {60, 40}, New Double() {90}, New Boolean() {True}, 4, 8, 0, 0)
            capped(0) = DrawSegment.Line(-shift.Item1, 0, -shift.Item1, 8)
            Dim closed = BendProfileDetector.Detect(capped, requireClosedEnds:=True)
            Expect(closed.Count = 1 AndAlso closed(0).Certain = shift.Item2, "Otsalõike joon " & shift.Item1 & " mm eemal: kindel=" & If(closed.Count = 1, closed(0).Certain.ToString(), "profiil puudub"))
        Next
        ' Sama Z-profiil DXF R12/R14 failina, kus kaared on kirjutatud ümberpööratuna (normaal −Z, keskpunkt ja nurgad objekti koordinaatides).
        For Each version In {"AC1009", "AC1014"}
            Dim dxfFile = Path.Combine(Path.GetTempPath(), "bend-flipped-" & Guid.NewGuid().ToString("N") & ".dxf")
            Try
                File.WriteAllLines(dxfFile, FlippedArcDxf(SideView(New Double() {23, 36, 22}, New Double() {90, 90}, New Boolean() {True, False}, 2, 2, 100, 50), version))
                Dim flipped = BendProfileDetector.DetectFile(dxfFile)
                Dim flippedLengths = If(flipped.Count = 1, flipped(0).Flanges.Select(Function(f) f.Length).ToArray(), Array.Empty(Of Double)())
                Expect(flipped.Count = 1 AndAlso flippedLengths.Length = 3 AndAlso Near(flippedLengths(1), 44) AndAlso Near(flipped(0).InnerRadii(0), 2) AndAlso
                    ((Near(flippedLengths(0), 27) AndAlso Near(flippedLengths(2), 26)) OrElse (Near(flippedLengths(0), 26) AndAlso Near(flippedLengths(2), 27))),
                    version & " ümberpööratud kaartega külgvaade: " & String.Join(" | ", flipped.Select(Function(p) p.Describe())))
            Finally
                File.Delete(dxfFile)
            End Try
        Next
    End Sub

    Private Function FlippedArcDxf(segments As List(Of DrawSegment), version As String) As List(Of String)
        Dim lines As New List(Of String) From {"0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", version, "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES"}
        Dim add = Sub(code As Integer, value As Double) lines.AddRange({code.ToString(CultureInfo.InvariantCulture), value.ToString("R", CultureInfo.InvariantCulture)})
        For Each segment In segments
            If segment.IsArc Then
                ' Normaal −Z: objekti x = −maailma x; vastupäeva nurgast a0 nurgani a1 on objekti koordinaatides 180° − a1 … 180° − a0.
                lines.AddRange({"0", "ARC", "8", "0"})
                add(10, -segment.CX) : add(20, segment.CY) : add(30, 0) : add(40, segment.R)
                add(50, 180 - segment.A1 * 180 / Math.PI) : add(51, 180 - segment.A0 * 180 / Math.PI)
                add(210, 0) : add(220, 0) : add(230, -1)
            Else
                lines.AddRange({"0", "LINE", "8", "0"})
                add(10, segment.X1) : add(20, segment.Y1) : add(30, 0) : add(11, segment.X2) : add(21, segment.Y2) : add(31, 0)
            End If
        Next
        lines.AddRange({"0", "ENDSEC", "0", "EOF"})
        Return lines
    End Function

    ' Tundmatu äär "x" kogupikkusest: L, U ja kaldpainetega profiil; võimatu kogupikkus annab selge vea.
    Private Sub Unknown()
        Dim data = SyntheticData()
        Dim s = Setup(data, "TEST", 2, 16, 2, 1)
        Expect(BendSolver.IsUnknown(" X ") AndAlso BendSolver.IsUnknown("x") AndAlso Not BendSolver.IsUnknown("10") AndAlso Not BendSolver.IsUnknown(Nothing), "x-märk")
        ' L 50/x välismõõtudes: kogupikkus piki x-äärt = selle ääre välismõõt.
        Dim l = Flanges(50, 90, 1)
        Expect(Near(BendSolver.Solve(l, 1, 80, DimensionMode.Outer, s), 80, 0.01), "L: x = kogupikkus")
        ' U 40/x/40: kogupikkus piki põhja = põhja välismõõt.
        Expect(Near(BendSolver.Solve(Flanges(40, 90, 1, 90, 40), 1, 120, DimensionMode.Outer, s), 120, 0.01), "U: x = põhja välismõõt")
        ' Kontroll tagurpidi: suvaline profiil kaldpainetega — arvuta ulatus teadaoleva x-iga ja lahenda sama x tagasi.
        Dim known = Flanges(20, -90, 47, -90, 45, -30, 20, 30, 130)
        Dim total = BendSolver.Extent(BendCalculator.Calculate(known, DimensionMode.Outer, s), 4)
        Dim asked = Flanges(20, -90, 47, -90, 45, -30, 20, 30, 1)
        Dim solved = BendSolver.Solve(asked, 4, total, DimensionMode.Outer, s)
        Expect(Near(solved, 130, 0.01) AndAlso total > 130, $"Kaldpainetega profiil: x = {solved}, kogupikkus {total}")
        ' Sama sisemõõtudes: tulemus on sisemõõt.
        Dim innerTotal = BendSolver.Extent(BendCalculator.Calculate(Flanges(50, 90, 76), DimensionMode.Inner, s), 1)
        Expect(Near(BendSolver.Solve(Flanges(50, 90, 1), 1, innerTotal, DimensionMode.Inner, s), 76, 0.01), "Sisemõõtudes x")
        ' Sirgelt mõõdetud kaldäär: 20 sirgelt 45° all = 28,284; aste 130 + 20 sirgelt annab ülemise osa otsast alumise nurgani 150.
        Expect(Near(BendSolver.FromProjection(20, 45), 28.284, 0.001) AndAlso Near(BendSolver.FromProjection(20, 30), 23.094, 0.001) AndAlso Near(BendSolver.FromProjection(10, 60), 20, 0.001), "Sirgelt mõõt → kaldääre pikkus")
        Dim joggle = BendGeometry.BuildProfile(BendCalculator.Calculate(Flanges(130, 45, BendSolver.FromProjection(20, 45), -45, 45), DimensionMode.Outer, s))
        ' Välismõõtude murdjoon: 130 piki x-telge, siis 28,284 45° all → x = 150.
        Expect(Near(130 + BendSolver.FromProjection(20, 45) * Math.Cos(Math.PI / 4), 150, 0.001) AndAlso joggle.FaceA.Count > 4, "Aste: 130 + 20 sirgelt = 150")
        For Each steep In New Double() {90, 0}
            Try
                BendSolver.FromProjection(20, steep)
                Expect(False, "Sirgelt mõõt " & steep.ToString() & "° juures peab andma vea")
            Catch ex As FormatException
            End Try
        Next
        ' Liiga väike kogupikkus ja kogupikkuse puudumine.
        For Each bad In New Double() {5, 0}
            Try
                BendSolver.Solve(Flanges(20, -90, 47, -90, 45, -30, 20, 30, 1), 4, bad, DimensionMode.Outer, s)
                Expect(False, "x: kogupikkus " & bad.ToString() & " peab andma vea")
            Catch ex As FormatException
                Expect(ex.Message.Contains("ogupikkus"), "x-i viga on arusaadav: " & ex.Message)
            End Try
        Next
    End Sub

    Private Sub Geometry()
        Dim nativeMaterial As New BendMaterial With {.Name = "S355MC", .HasNativeSpringBack = True}
        Dim nativeTable As New BendTableSet With {.Thickness = 3, .DieWidth = 16, .DieRadius = 2, .PunchRadius = 1}
        nativeTable.Entries.Add(New BendTableEntry With {.Angle = 90, .DeltaX = 5.33, .MValue = 6.33})
        nativeTable.Entries.Add(New BendTableEntry With {.Angle = 120, .DeltaX = 2.47, .MValue = 4.04})
        nativeMaterial.Tables.Add(nativeTable)
        Dim nativeSetup As New BendSetup With {.Material = nativeMaterial, .Machine = PressBrakeMachine.Xpert320Name, .Thickness = 3,
            .Die = New DieTool With {.OpeningWidth = 16, .OpeningRadius = 2}, .Punch = New PunchTool With {.Radius = 1}}
        Dim profileFlanges = {New BendFlange With {.Length = 50, .BendAngle = 90, .Up = True},
            New BendFlange With {.Length = 50, .BendAngle = 60, .Up = True}, New BendFlange With {.Length = 50}}
        Dim imported = BendCalculator.Calculate(profileFlanges, DimensionMode.Outer, nativeSetup)
        Expect(Near(imported.RadiusAt(0), 2.83) AndAlso Near(imported.RadiusAt(1), 2.638, 0.001) AndAlso
            Near(BendAdvisor.RadiusOf(nativeMaterial, 3, nativeSetup.Die, nativeSetup.Punch, nativeSetup.Machine, 60), imported.RadiusAt(1)), "Iga nurk kasutab enda BySofti raadiust ka tööriistade valikul")
        Dim shape = BendGeometry.BuildProfile(imported)
        For bend = 0 To imported.BendCount - 1
            Dim start = shape.FaceB(shape.SegmentBend.IndexOf(bend))
            Dim finish = shape.FaceB(shape.SegmentBend.LastIndexOf(bend) + 1)
            Dim chord = Math.Sqrt((start.X - finish.X) ^ 2 + (start.Y - finish.Y) ^ 2)
            Expect(Near(chord, 2 * imported.RadiusAt(bend) * Math.Sin(imported.Angles(bend) * Math.PI / 360)), "3D-võrgu paindekaar järgib selle painde siseraadiust")
        Next
        nativeMaterial.HasNativeSpringBack = False
        Dim withoutNativeGeometry = BendCalculator.Calculate(profileFlanges, DimensionMode.Outer, nativeSetup)
        Expect(Near(imported.FlatLength, withoutNativeGeometry.FlatLength), "3D raadius ei muuda pinnalaotuse arvutust")
        nativeSetup.Punch = New PunchTool With {.Radius = 5}
        Dim changedPunch = BendCalculator.Calculate(profileFlanges, DimensionMode.Outer, nativeSetup)
        Expect(changedPunch.BendRadii.All(Function(radius) Near(radius, 5)), "Lähima tabeli väiksem tempel ei muuda valitud templi 3D raadiust")

        Dim data = SyntheticData()
        Dim s = Setup(data, "TEST", 2, 16, 2, 1)
        Dim l = BendCalculator.Calculate(Flanges(50, 90, 50), DimensionMode.Outer, s)
        Dim profile = BendGeometry.BuildProfile(l)
        Dim last = profile.FaceA.Count - 1
        ' L 50/50: pind A (välispind) lõpeb punktis (50, 50), pind B (sisepind) punktis (48, 50).
        Expect(Near(profile.FaceA(last).X, 50) AndAlso Near(profile.FaceA(last).Y, 50) AndAlso Near(profile.FaceB(last).X, 48) AndAlso Near(profile.FaceB(last).Y, 50), $"L-profiili lõpp: ({profile.FaceA(last).X}; {profile.FaceA(last).Y})")
        Expect(profile.FaceA.Count = 9 AndAlso profile.SegmentBend.Where(Function(b) b = 0).Count() = 6, "L-profiili lõigud: 2 sirget + 6 kaarelõiku")
        ' Z 30/40/30 (üles, alla): lõpp (58, 38) ja (58, 40).
        Dim z = BendGeometry.BuildProfile(BendCalculator.Calculate(Flanges(30, 90, 40, -90, 30), DimensionMode.Outer, s))
        Dim zl = z.FaceA.Count - 1
        Expect(Near(z.FaceA(zl).X, 58) AndAlso Near(z.FaceA(zl).Y, 38) AndAlso Near(z.FaceB(zl).Y, 40), $"Z-profiili lõpp: ({z.FaceA(zl).X}; {z.FaceA(zl).Y})")
        ' Paine 45°: lõpp (50 + 50·cos45; 50·sin45).
        Dim p45 = BendGeometry.BuildProfile(BendCalculator.Calculate(Flanges(50, 45, 50), DimensionMode.Outer, s))
        Expect(Near(p45.FaceA(p45.FaceA.Count - 1).X, 85.3553, 0.001) AndAlso Near(p45.FaceA(p45.FaceA.Count - 1).Y, 35.3553, 0.001), "45° profiili lõpp")
        ' Painutamata (simulatsiooni algus): profiil on sirge ja sama pikk kui pinnalaotus (neutraalkiht).
        Dim flat = BendGeometry.BuildProfile(l, New Double() {0})
        Expect(Near(flat.FaceA(flat.FaceA.Count - 1).Y, 0) AndAlso Math.Abs(flat.FaceA(flat.FaceA.Count - 1).X - l.FlatLength) < 0.05, "Painutamata profiil = pinnalaotus: " & flat.FaceA(flat.FaceA.Count - 1).X & " / " & l.FlatLength)
        ' Võrk: 4·lõike + 2 nelinurka, ühiknormaalid, z = 0…laius.
        Dim mesh = BendGeometry.BuildMesh(profile, 100)
        Expect(mesh.Count = 34, "Võrgu nelinurki: " & mesh.Count)
        Expect(mesh.All(Function(q) Math.Abs(q.Normal.X ^ 2 + q.Normal.Y ^ 2 + q.Normal.Z ^ 2 - 1) < 0.000001), "Ühiknormaalid")
        Expect(mesh.SelectMany(Function(q) q.Corners).Min(Function(c) c.Z) = 0 AndAlso mesh.SelectMany(Function(q) q.Corners).Max(Function(c) c.Z) = 100, "Võrgu laius")
        ' Normaalid väljapoole: esimese ääre pind A vaatab alla (−y), pind B üles (+y).
        Expect(mesh(0).Normal.Y < -0.99 AndAlso mesh(1).Normal.Y > 0.99 AndAlso mesh(2).Normal.Z < -0.99 AndAlso mesh(3).Normal.Z > 0.99, "Normaalide suund")
        ' Projektsioon: otsevaates (0°, 0°) jäävad ainult +z pinnad, kaugemast lähemani; pööratuna on nähtavaid rohkem.
        Dim front = BendGeometry.Project(mesh, 0, 0)
        Expect(front.Count = 8 AndAlso front.All(Function(q) q.Shade > 0.35 AndAlso q.Shade <= 1.0), "Otsevaate pinnad: " & front.Count)
        Dim turned = BendGeometry.Project(mesh, -35, 25)
        Expect(turned.Count > 8 AndAlso Enumerable.Range(1, turned.Count - 1).All(Function(i) turned(i).Depth >= turned(i - 1).Depth), "Pööratud vaade on sügavuse järgi järjestatud")
        Dim centre As Vec3
        Expect(BendGeometry.Bounds(mesh, centre) > 50 AndAlso Near(centre.Z, 50), "Võrgu keskpunkt")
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
