Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Text.Json
Imports DxfSorter.Bending
Imports DxfSorter.Import

' Testirežiim ilma aknata (kasutaja 19.12.2026, 1.13.30): kaust päris jooniseid (PDF, DXF, DWG) läbib samad sammud, mida
' Painutus ja Jooniste puhastaja teevad, ja iga faili kohta kirjutatakse üks JSON-rida (mis leiti, hoiatused, vead, aeg).
' Midagi ei salvestata sisendkausta; laserivalmis väljund läheb ajutisse kausta ja kustutatakse.
' Kasutus: --batch <kaust> <raport.jsonl> [max failide arv]. Raporti lõpus on kokkuvõtte rida ("kokkuvote").
Module FileBatch
    Private ReadOnly Extensions As String() = {".pdf", ".dxf", ".dwg"}

    Sub Run(folder As String, report As String, Optional limit As Integer = Integer.MaxValue)
        Dim inputs = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories).
            Where(Function(f) Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())).
            OrderBy(Function(f) f, StringComparer.OrdinalIgnoreCase).Take(limit).ToList()
        Dim temp = Path.Combine(Path.GetTempPath(), "lehemeister-batch-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Dim dir = Path.GetDirectoryName(Path.GetFullPath(report))
        If Not String.IsNullOrEmpty(dir) Then Directory.CreateDirectory(dir)
        Dim verdicts As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
        Dim total = Stopwatch.StartNew()
        Try
            Using writer As New StreamWriter(report, False, New Text.UTF8Encoding(False))
                For Each file In inputs
                    Dim row As New Dictionary(Of String, Object)
                    row("fail") = Path.GetRelativePath(folder, file)
                    Dim watch = Stopwatch.StartNew()
                    Try
                        If Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase) Then
                            ReadPdf(file, row)
                        Else
                            ReadCad(file, row, temp)
                        End If
                    Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                        row("tulemus") = "viga"
                        row("viga") = ex.GetType().Name & ": " & ex.Message
                    End Try
                    row("ms") = watch.ElapsedMilliseconds
                    Dim verdict = CStr(row("tulemus"))
                    verdicts(verdict) = If(verdicts.ContainsKey(verdict), verdicts(verdict), 0) + 1
                    writer.WriteLine(JsonSerializer.Serialize(row))
                    writer.Flush()
                    Console.WriteLine($"{verdict,-22} {watch.ElapsedMilliseconds,6} ms  {row("fail")}")
                Next
                Dim summary As New Dictionary(Of String, Object) From {
                    {"kokkuvote", True}, {"faile", inputs.Count}, {"sekundit", Math.Round(total.Elapsed.TotalSeconds, 1)},
                    {"tulemused", verdicts}, {"versioon", GetType(FileBatch).Assembly.GetName().Version?.ToString()}}
                writer.WriteLine(JsonSerializer.Serialize(summary))
            End Using
        Finally
            Try
                Directory.Delete(temp, True)
            Catch ex As IOException
            End Try
        End Try
        Console.WriteLine("Kokku " & inputs.Count.ToString(CultureInfo.InvariantCulture) & " faili: " &
                          String.Join(", ", verdicts.OrderByDescending(Function(v) v.Value).Select(Function(v) v.Key & " " & v.Value.ToString(CultureInfo.InvariantCulture))))
    End Sub

    ' PDF: sama järjekord mis Painutuse "Ava joonis" (BendCheckForm.TryAutoFlatDrawing → TryProfileDrawing → import käsitsi).
    Private Sub ReadPdf(file As String, row As Dictionary(Of String, Object))
        row("liik") = "pdf"
        row("lehti") = PdfImporter.PageCount(file)
        Dim text = ""
        Try
            text = PdfImporter.PlainText(file)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            row("tekst_viga") = ex.Message
        End Try
        Dim facts = DrawingFacts.FromText(text)
        If Double.IsFinite(facts.Thickness) Then row("paksus") = facts.Thickness
        If facts.MaterialToken <> "" Then row("materjal") = facts.MaterialToken
        If Double.IsFinite(facts.DrawingScale) Then row("motkava") = facts.DrawingScale

        ' 1. Pinnalaotus: DOWN/UP märkega paindejooned.
        Dim marks = PdfBendMarks.Read(file)
        Dim noted = marks.Marks.Where(Function(m) Not Double.IsNaN(m.Angle)).ToList()
        row("paindejooni") = marks.Marks.Count
        row("markega") = noted.Count
        row("markused") = marks.Notes.ToList()
        If noted.Count > 0 Then
            row("painded") = noted.Select(Function(m) If(m.Up, "UP ", "DOWN ") & m.Angle.ToString("0.##", CultureInfo.InvariantCulture) &
                                                   "° R " & m.Radius.ToString("0.##", CultureInfo.InvariantCulture)).ToList()
            row("leht") = marks.PageNumber
            If marks.HasBox Then
                Try
                    Dim scale = marks.ViewScale(facts.DrawingScale, facts.FlatLength, facts.FlatWidth)
                    Dim view = marks.ViewDocument(scale)
                    If view IsNot Nothing Then
                        Dim blank = FlatBlank.FromDocument(view)
                        row("laotus_mm") = Math.Round(blank.BoxLength, 1).ToString(CultureInfo.InvariantCulture) & " x " & Math.Round(blank.BoxWidth, 1).ToString(CultureInfo.InvariantCulture)
                        row("avasid") = blank.Holes.Count
                    End If
                    If marks.ViewNotes.Count > 0 Then row("vaate_markused") = marks.ViewNotes.ToList()
                Catch ex As InvalidDataException
                    row("laotuse_viga") = ex.Message
                End Try
            Else
                row("laotuse_viga") = "lahtilaotuse vaadet (kasti) ei leitud"
            End If
            row("tulemus") = If(row.ContainsKey("laotus_mm"), "pinnalaotus", "pinnalaotus ilma kontuurita")
            Return
        End If

        ' 2. Mõõdistatud vaated (plaat või painutatud detail).
        Dim production As ProfileDrawingResult = Nothing
        Try
            production = ProductionPdf.Read(file, facts)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            row("vaated_viga") = ex.Message
        End Try
        If production IsNot Nothing Then
            row("tulemus") = If(production.Marks.Count = 0, "plaat (vaated)", "painutus (vaated)")
            row("vaated_markused") = production.Notes.ToList()
            row("painded_n") = production.Marks.Count
            Return
        End If

        ' 3. Profiilijoonis (lõige + eestvaade), kuni 3 lehte.
        Try
            For page = 1 To Math.Min(PdfImporter.PageCount(file), 3)
                Dim document = PdfImporter.Import(file, New PdfImportOptions With {.Page = page, .ScaleFactor = 1, .IncludeTexts = True, .BendingGeometry = True}).ToDxf(False)
                Dim result = ProfileDrawing.Read(document, facts)
                If result IsNot Nothing Then
                    row("tulemus") = "profiilijoonis"
                    row("leht") = page
                    row("painded_n") = result.Marks.Count
                    row("profiili_markused") = result.Notes.ToList()
                    Return
                End If
            Next
        Catch ex As InvalidDataException
            row("tulemus") = "profiilijoonis, laotust ei saanud"
            row("viga") = ex.Message
            Return
        End Try
        row("tulemus") = If(facts.HasDirectionWords, "ebaselge (UP/DOWN tekstis)", "ebaselge")
    End Sub

    ' DXF/DWG: Jooniste puhastaja vaikevalikutega + laserivalmis väljund; lisaks, kas see on lahtilaotus või paindemärkidega joonisleht.
    Private Sub ReadCad(file As String, row As Dictionary(Of String, Object), temp As String)
        row("liik") = Path.GetExtension(file).TrimStart("."c).ToLowerInvariant()
        Dim plan = DxfSorter.DrawingCleaner.Analyze(file, New DxfSorter.CleaningOptions())
        row("objekte") = plan.OriginalCount
        row("alles") = plan.KeptCount
        If plan.KeptCount = 0 Then
            row("tulemus") = "puhastus: kõik eemaldataks"
            Return
        End If
        Dim target = Path.Combine(temp, Guid.NewGuid().ToString("N") & "_laser.dxf")
        Dim info = DxfSorter.LaserReady.Export(plan, target)
        row("loikeid") = info.CutCount
        row("paindejooni") = info.BendCount
        row("lahtisi_otsi") = info.OpenEnds
        row("teisendamata") = info.Unconverted
        row("moot_mm") = Math.Round(info.Width, 1).ToString(CultureInfo.InvariantCulture) & " x " & Math.Round(info.Height, 1).ToString(CultureInfo.InvariantCulture)
        row("laser_kokkuvote") = info.Text()
        Dim verdict = If(info.OpenEnds > 0, "laser: lahtised otsad", If(info.Unconverted > 0, "laser: teisendamata", "laser OK"))
        Try
            Dim sheet = DrawingSheetBends.Read(file)
            If sheet IsNot Nothing AndAlso sheet.Marks.Count > 0 Then
                row("joonislehe_painded") = sheet.Marks.Count
                row("joonislehe_laotus") = sheet.Blank IsNot Nothing
                verdict &= " + painded"
            End If
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException
            row("joonisleht_viga") = ex.Message
        End Try
        row("tulemus") = verdict
    End Sub
End Module
