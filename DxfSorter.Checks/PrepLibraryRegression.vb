Imports System.Globalization
Imports System.IO
Imports System.Text.Json
Imports System.Threading
Imports Logger = FinestSteelCalculator.App.Wpf.AppLogger

' DrawingPrep (Calculaatori 2.7.27 puhastaja teek) korrastaja sillast: mõõtkava, leht, vaated, hoiatus ja aruande plokk.
' Testjoonised kirjutab DrawingPrep.Regression --write-prep-fixtures (sünteetilised, ACadSharp).
' Silla otsustusloogika (tekstid, hoiatus, aruanne) on kontrollitud käsitsi koostatud tulemustega, ilma fikstuurideta;
' vead, ajapiir ja katkestus ning logi läbiviik on kontrollitud päris failidega.
Module PrepLibraryRegression
    Public Sub Run(fixtures As String)
        Dim workspacesBefore = WorkspaceFolders()
        For Each name In {"scale6.dwg", "scale6.dxf"}
            Dim r = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, name))
            Require(r.ScaleState = "Ok" AndAlso r.Scale.HasValue AndAlso Math.Abs(r.Scale.Value - 6) < 0.000001, name & ": mõõtkava peab olema Ok ×6, sai " & r.ScaleState & " " & r.ScaleText & " " & r.ErrorText)
            Require(r.Evidence >= 1, name & ": mõõtkaval peab olema tõend")
            Require(r.SheetFrame AndAlso r.TitleBlocks >= 1, name & ": leheraam ja kirjanurk peavad olema leitud")
            Require(r.ViewCandidates <= 1, name & ": ühe vaatega joonisel ei tohi olla vaate valikut")
            Require(r.ScaleText = "✔ ×6", name & ": mõõtkava tekst, sai " & r.ScaleText)
            Require(r.DimensionRemovalWarning() IsNot Nothing, name & ": mõõtude eemaldamine kaotab ×6 tõendi, hoiatus puudub")
        Next
        Dim views = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "three-views.dwg"))
        Require(views.ViewCandidates = 3, "three-views.dwg: 3 sarnast vaadet, sai " & views.ViewCandidates.ToString() & " " & views.ErrorText)
        Require(views.SheetText.Contains("3 sarnast vaadet"), "three-views.dwg: lehe tekst, sai " & views.SheetText)
        Require(views.DimensionRemovalWarning() IsNot Nothing, "three-views.dwg: mitme vaate korral peab olema hoiatus")
        Dim unitless = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "unitless.dxf"))
        Require(unitless.ScaleState = "Unknown" AndAlso unitless.Evidence = 0, "unitless.dxf: mõõtkava teadmata ja tõendeid 0, sai " & unitless.ScaleState & " " & unitless.ErrorText)
        Require(unitless.DimensionRemovalWarning() Is Nothing, "unitless.dxf: mõõtudeta joonisel pole midagi kaotada, hoiatust ei tohi olla")
        Require(unitless.ScaleText = "✖ teadmata", "unitless.dxf: mõõtkava tekst, sai " & unitless.ScaleText)
        Dim pdf = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "joonis.pdf"))
        Require(pdf.ScaleState = "NotApplicable" AndAlso pdf.ScaleText = "—" AndAlso pdf.DimensionRemovalWarning() Is Nothing, "PDF-i ei analüüsita (—)")
        Dim missing = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "puudub.dxf"))
        Require(missing.ScaleState = "Error" AndAlso Not String.IsNullOrEmpty(missing.ErrorText), "puuduv fail annab vea, mitte erindi")
        Require(Not missing.TimedOut AndAlso missing.ScaleText = "analüüs ebaõnnestus", "puuduv fail: ajapiiri tunnust ei tohi olla ja rea tekst on 'analüüs ebaõnnestus', sai " & missing.TimedOut.ToString() & " " & missing.ScaleText)
        Require(Not DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "scale6.dxf")).TimedOut, "terve joonis: ajapiiri tunnust ei tohi olla")
        Dim report = JsonSerializer.Serialize(DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "scale6.dxf")).ToReport())
        For Each key In {"""library"":""DrawingPrep""", """library_source_commit"":""bb7107b""", """scale_state"":""Ok""", """scale"":6", """sheet_frame"":true", """view_candidates"":"}
            Require(report.Contains(key), "aruande plokis puudub " & key & ": " & report)
        Next
        ' Kontrolli jooksu ajaks seatud sink (nt korrastaja enda oma) peab pärast kontrolli tagasi olema.
        Dim outer As Action(Of String, String) = Sub(category As String, message As String)
                                                     ' ei tee midagi: kontrolli ainult, et see sink taastatakse
                                                 End Sub
        Dim fixtureChecks As Integer
        DxfSorter.DrawingPrepAnalysis.LogSink = outer
        Try
            fixtureChecks = SinkAndFailureChecks(fixtures)
            Require(DxfSorter.DrawingPrepAnalysis.LogSink Is outer, "logi kontroll peab eelmise sink'i taastama")
        Finally
            DxfSorter.DrawingPrepAnalysis.LogSink = Nothing
        End Try
        AnalyzableChecks()
        ScaleTextTable()
        SheetTextTable()
        WarningTable()
        ReportTable()
        TimeoutAndCancelChecks(fixtures)
        Dim leftovers = WorkspaceFolders()
        leftovers.ExceptWith(workspacesBefore)
        Require(leftovers.Count = 0, "analüüs jättis ajutised kaustad alles: " & String.Join(", ", leftovers))
        Console.WriteLine("PASS: DrawingPrep korrastaja sillas: ×6 DWG/DXF, raam, kirjanurk, 3 vaadet, teadmata mõõtkava, PDF '—', viga, aruande plokk, logi läbiviik (" & fixtureChecks.ToString(CultureInfo.InvariantCulture) & " logirida), otsustustabelid, ajapiir, katkestus.")
    End Sub

    ' Silla ajutised kaustad (DxfSorter-DrawingPrep\<guid>): pärast analüüsi (ka vea, ajapiiri ja katkestuse korral) ei tohi ükski alles olla.
    Private Function WorkspaceFolders() As HashSet(Of String)
        Dim root = Path.Combine(Path.GetTempPath(), "DxfSorter-DrawingPrep")
        Return If(Directory.Exists(root), New HashSet(Of String)(Directory.GetDirectories(root), StringComparer.OrdinalIgnoreCase), New HashSet(Of String)(StringComparer.OrdinalIgnoreCase))
    End Function

    ' Logi-sink: seadmine/lugemine käib läbi silla, silla enda veateated jõuavad sink'i ja eelmine sink taastatakse.
    Private Function SinkAndFailureChecks(fixtures As String) As Integer
        Dim logged As New List(Of String)
        Dim handler As Action(Of String, String) = Sub(category As String, message As String)
                                                       SyncLock logged
                                                           logged.Add(category & ": " & message)
                                                       End SyncLock
                                                   End Sub
        Dim previous = DxfSorter.DrawingPrepAnalysis.LogSink
        Dim total = 0
        Dim scratch = Path.Combine(Path.GetTempPath(), "prep-checks-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(scratch)
        Try
            DxfSorter.DrawingPrepAnalysis.LogSink = handler
            Require(DxfSorter.DrawingPrepAnalysis.LogSink Is handler, "LogSink peab tagastama seatud sink'i")
            Logger.Log("Test", "x")
            Require(logged.Count = 1 AndAlso logged(0) = "Test: x", "teegi logirida peab jõudma sink'i kategooria ja teatega, sai " & String.Join(" | ", logged))
            logged.Clear()

            ' Ootamatu viga: ErrorText jääb lühikeseks, aga logisse jõuavad tüüp, teade ja failinimi (mitte kaust).
            Dim missingPath = Path.Combine(fixtures, "puudub.dxf")
            Dim missing = DxfSorter.DrawingPrepAnalysis.Analyze(missingPath)
            Require(missing.ScaleState = "Error", "puuduv fail: olek peab olema Error, sai " & missing.ScaleState)
            Require(logged.Count >= 1 AndAlso logged.All(Function(line) line.StartsWith("Puhastaja: ", StringComparison.Ordinal)), "puuduv fail: logi kategooria peab olema Puhastaja, sai " & String.Join(" | ", logged))
            Dim missingLog = String.Join(Environment.NewLine, logged)
            Require(missingLog.Contains("puudub.dxf") AndAlso missingLog.Contains("FileNotFoundException"), "puuduv fail: logis peavad olema failinimi ja erindi tüüp, sai " & missingLog)
            Require(logged.Any(Function(line) line.StartsWith("Puhastaja: puudub.dxf: FileNotFoundException: ", StringComparison.Ordinal)), "puuduv fail: logis peab olema üherealine kokkuvõte (failinimi, tüüp, teade), sai " & missingLog)
            Require(missingLog.Contains(" at "), "puuduv fail: logis peab olema veajälg, sai " & missingLog)
            Require(Not String.IsNullOrEmpty(missing.ErrorDetail) AndAlso missing.ErrorDetail.Contains("FileNotFoundException") AndAlso missing.ErrorDetail.Contains(" at "), "puuduv fail: ErrorDetail peab sisaldama tüüpi ja veajälge, sai " & missing.ErrorDetail)
            total += logged.Count
            logged.Clear()

            ' Vigane DWG: teek pakib algse erindi InvalidDataException-i InnerException-iks; see peab logisse jõudma.
            Dim damaged = Path.Combine(scratch, "vigane.dwg")
            File.WriteAllBytes(damaged, New Byte(63) {})
            Dim damagedResult = DxfSorter.DrawingPrepAnalysis.Analyze(damaged)
            Require(damagedResult.ScaleState = "Error" AndAlso Not String.IsNullOrEmpty(damagedResult.ErrorText), "vigane DWG: peab andma vea, sai " & damagedResult.ScaleState)
            Dim damagedLog = String.Join(Environment.NewLine, logged)
            Require(damagedLog.Contains("InvalidDataException") AndAlso damagedLog.Contains("--->"), "vigane DWG: logis peavad olema välimine ja sisemine erind, sai " & damagedLog)
            Require(damagedResult.ErrorDetail IsNot Nothing AndAlso damagedResult.ErrorDetail.Contains("--->"), "vigane DWG: ErrorDetail peab sisaldama sisemist erindit, sai " & damagedResult.ErrorDetail)
            Require(damagedResult.ErrorText.StartsWith("DWG teisendamine", StringComparison.Ordinal) AndAlso Not damagedResult.ErrorText.Contains("--->"), "vigane DWG: tabelisse läheb ainult lühike põhjus, sai " & damagedResult.ErrorText)
            total += logged.Count
            logged.Clear()

            ' Ajapiiri haru logib samuti (muidu jääb kadunud analüüs logis nähtamatuks).
            Dim timedOut = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "scale6.dxf"), TimeSpan.Zero)
            Require(timedOut.ScaleState = "Error" AndAlso timedOut.ErrorDetail Is Nothing, "ajapiir: olek peab olema Error ja ErrorDetail tühi, sai " & timedOut.ScaleState & " " & timedOut.ErrorDetail)
            Require(logged.Count = 1 AndAlso logged(0).StartsWith("Puhastaja: ", StringComparison.Ordinal) AndAlso logged(0).Contains("scale6.dxf") AndAlso logged(0).Contains("katkestati"), "ajapiir: logis peab olema Puhastaja rida failinime ja sõnaga katkestati, sai " & String.Join(" | ", logged))
            total += logged.Count
            logged.Clear()

            ' Õnnestunud analüüs ei logi midagi (sünteetilised fikstuurid ei vaja teegi märkusi).
            DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "scale6.dwg"))
            Require(logged.Count = 0, "terve joonis ei tohi logisse kirjutada, sai " & String.Join(" | ", logged))

            Return total
        Finally
            DxfSorter.DrawingPrepAnalysis.LogSink = previous
            Try
                Directory.Delete(scratch, True)
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        End Try
    End Function

    Private Function Make(state As String, Optional scale As Double? = Nothing, Optional evidence As Integer = 0, Optional frame As Boolean = False, Optional titleBlocks As Integer = 0, Optional viewCandidates As Integer = 0) As DxfSorter.DrawingPrepResult
        Return New DxfSorter.DrawingPrepResult With {.SourcePath = "x.dxf", .ScaleState = state, .Scale = scale, .Evidence = evidence, .SheetFrame = frame, .TitleBlocks = titleBlocks, .ViewCandidates = viewCandidates}
    End Function

    Private Sub AnalyzableChecks()
        For Each name In {"a.dxf", "A.DXF", "a.dwg", "A.Dwg", "C:\x y\b.dxf"}
            Require(DxfSorter.DrawingPrepAnalysis.IsAnalyzable(name), "IsAnalyzable: " & name & " peab olema analüüsitav")
        Next
        For Each name In {"a.pdf", "a.step", "a.stp", "a.iges", "a.dxf.bak", "dxf", ""}
            Require(Not DxfSorter.DrawingPrepAnalysis.IsAnalyzable(name), "IsAnalyzable: '" & name & "' ei tohi olla analüüsitav")
        Next
    End Sub

    Private Sub ExpectScaleText(state As String, scale As Double?, expected As String)
        Dim actual = Make(state, scale).ScaleText
        Require(actual = expected, "ScaleText " & state & " " & If(scale.HasValue, scale.Value.ToString(CultureInfo.InvariantCulture), "-") & ": oodatud '" & expected & "', sai '" & actual & "'")
    End Sub

    ' Kavand 4.1: mõõtkava veeru tekst igale olekule; Error-olek kavand 4.2 (analüüs ebaõnnestus).
    Private Sub ScaleTextTable()
        ExpectScaleText("NotApplicable", Nothing, "—")
        ExpectScaleText("Error", Nothing, "analüüs ebaõnnestus")
        ExpectScaleText("Error", 6, "analüüs ebaõnnestus")
        Dim timeoutText = New DxfSorter.DrawingPrepResult With {.ScaleState = "Error", .ErrorText = "analüüs katkestati (ajapiir 3 min)", .TimedOut = True}.ScaleText
        Require(timeoutText = "analüüs katkestati (ajapiir)", "ScaleText Error + ajapiir: oodatud 'analüüs katkestati (ajapiir)', sai '" & timeoutText & "'")
        ExpectScaleText("Ok", 6, "✔ ×6")
        ExpectScaleText("Ok", 1, "✔ ×1")
        ExpectScaleText("Ok", 2.5, "✔ ×2,5")
        ExpectScaleText("Ok", 0.125, "✔ ×0,125")
        ExpectScaleText("Ok", Nothing, "✔ ×?")
        ExpectScaleText("Assumed", 1, "⚠ ×1 eeldatud")
        ExpectScaleText("Assumed", Nothing, "⚠ ×1 eeldatud")
        ExpectScaleText("Check", 4, "⚠ kontrolli ×4")
        ExpectScaleText("Check", Nothing, "⚠ kontrolli")
        ExpectScaleText("Conflict", 6, "✖ vastuolu")
        ExpectScaleText("Conflict", Nothing, "✖ vastuolu")
        ExpectScaleText("Unknown", Nothing, "✖ teadmata")
        ExpectScaleText("Unknown", 6, "✖ teadmata")
        ' Komakoht ei sõltu arvuti keelest.
        Dim culture = CultureInfo.CurrentCulture
        Try
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US")
            ExpectScaleText("Ok", 2.5, "✔ ×2,5")
        Finally
            CultureInfo.CurrentCulture = culture
        End Try
    End Sub

    Private Sub ExpectSheetText(label As String, r As DxfSorter.DrawingPrepResult, expected As String)
        Require(r.SheetText = expected, "SheetText " & label & ": oodatud '" & expected & "', sai '" & r.SheetText & "'")
    End Sub

    ' Kavand 4.1: Leht/vaated veerg; mitteanalüüsitud (PDF, viga) real "—".
    Private Sub SheetTextTable()
        ExpectSheetText("NotApplicable", Make("NotApplicable", Nothing, 3, True, 2, 3), "—")
        ExpectSheetText("Error", Make("Error", Nothing, 3, True, 2, 3), "—")
        ExpectSheetText("raam + 1 kirjanurk", Make("Ok", 6, 4, True, 1, 0), "raam, 1 kirjanurk, 1 vaade")
        ExpectSheetText("1 vaate kandidaat", Make("Ok", 6, 4, True, 1, 1), "raam, 1 kirjanurk, 1 vaade")
        ExpectSheetText("2 vaadet", Make("Ok", 6, 4, True, 1, 2), "raam, 1 kirjanurk, 2 sarnast vaadet – vali vaade")
        ExpectSheetText("mitu kirjanurka", Make("Check", 6, 4, True, 2, 3), "raam, 2 kirjanurka, 3 sarnast vaadet – vali vaade")
        ExpectSheetText("ilma raamita", Make("Unknown", Nothing, 0, False, 2, 0), "2 kirjanurka, 1 vaade")
        ExpectSheetText("tühi leht", Make("Unknown"), "1 vaade")
        ExpectSheetText("ainult raam", Make("Assumed", 1, 0, True, 0, 0), "raam, 1 vaade")
    End Sub

    Private Sub ExpectWarning(label As String, r As DxfSorter.DrawingPrepResult, Optional contains As String = Nothing)
        Dim text = r.DimensionRemovalWarning()
        Require(text IsNot Nothing, "hoiatus " & label & ": hoiatus peab olema")
        If contains IsNot Nothing Then Require(text.Contains(contains), "hoiatus " & label & ": tekstis peab olema '" & contains & "', sai '" & text & "'")
    End Sub

    Private Sub ExpectNoWarning(label As String, r As DxfSorter.DrawingPrepResult)
        Dim text = r.DimensionRemovalWarning()
        Require(text Is Nothing, "hoiatus " & label & ": hoiatust ei tohi olla, sai '" & text & "'")
    End Sub

    ' Kavand 4.1: hoiatus tekib, kui mõõtude eemaldamine kaotaks tõendi: tõendeid >= 1 ning (mõõtkava <> 1 või olek <> Ok), või rohkem kui üks sarnane vaade.
    Private Sub WarningTable()
        ExpectNoWarning("mitteanalüüsitud (PDF), tõendid ja vaated", Make("NotApplicable", 6, 3, True, 1, 3))
        ExpectNoWarning("analüüs ebaõnnestus, tõendid ja vaated", Make("Error", 6, 3, True, 1, 3))
        ' Tavaline 1:1 joonis mõõtudega: mõõtude eemaldamine ei muuda Calculaatori mõõtkava.
        ExpectNoWarning("Ok ×1 tõenditega", Make("Ok", 1, 2, True, 1, 0))
        ExpectNoWarning("Ok ×1 ühe vaatega", Make("Ok", 1, 2, True, 1, 1))
        ExpectNoWarning("Ok ×1 (ujukomaviga talutakse)", Make("Ok", 1.0000000001, 2, True, 1, 0))
        ExpectNoWarning("Ok ×1 ilma tõenditeta", Make("Ok", 1, 0))
        ExpectNoWarning("Ok ×6 ilma tõenditeta", Make("Ok", 6, 0))
        ExpectNoWarning("Unknown ilma tõenditeta", Make("Unknown"))
        ExpectNoWarning("Assumed ilma tõenditeta", Make("Assumed", 1, 0))
        ExpectWarning("Ok ×6", Make("Ok", 6, 2, True, 1, 0), "✔ ×6")
        ExpectWarning("Ok ×0,5", Make("Ok", 0.5, 1, True, 1, 0), "×0,5")
        ExpectWarning("Ok ilma mõõtkavata", Make("Ok", Nothing, 1, True, 1, 0), "✔ ×?")
        ExpectWarning("Check ×1", Make("Check", 1, 2, True, 1, 0), "⚠ kontrolli ×1")
        ExpectWarning("Check ilma mõõtkavata", Make("Check", Nothing, 1, True, 1, 0), "⚠ kontrolli")
        ExpectWarning("Assumed ×1 tõenditega", Make("Assumed", 1, 1, True, 1, 0), "⚠ ×1 eeldatud")
        ExpectWarning("Conflict", Make("Conflict", Nothing, 2, True, 1, 0), "✖ vastuolu")
        ExpectWarning("Unknown tõenditega", Make("Unknown", Nothing, 1, True, 1, 0), "✖ teadmata")
        ' Mitu sarnast vaadet annab hoiatuse ka siis, kui mõõtkava on Ok ×1 või tõendeid pole.
        ExpectWarning("2 vaadet, Ok ×1", Make("Ok", 1, 2, True, 1, 2), "2 sarnast mõõdetud vaadet")
        ExpectWarning("3 vaadet, tõendeid pole", Make("Unknown", Nothing, 0, True, 1, 3), "3 sarnast mõõdetud vaadet")
        ExpectWarning("3 vaadet, Ok ×6", Make("Ok", 6, 4, True, 1, 3), "3 sarnast mõõdetud vaadet")
    End Sub

    ' Kavand 4.2: aruande plokk; "error" tuleb ainult vea korral ja veajälg aruandesse ei lähe.
    Private Sub ReportTable()
        Dim ok = Make("Ok", 6, 4, True, 1, 0).ToReport()
        Require(Not ok.ContainsKey("error"), "aruanne: veata tulemusel ei tohi olla 'error' välja")
        Require(CStr(ok("library")) = "DrawingPrep" AndAlso CStr(ok("library_source_commit")) = DxfSorter.DrawingPrepAnalysis.SourceCommit AndAlso CStr(ok("scale_state")) = "Ok", "aruanne: raamatukogu ja olek")
        Require(CInt(ok("scale_evidence_count")) = 4 AndAlso CBool(ok("sheet_frame")) AndAlso CInt(ok("title_blocks")) = 1 AndAlso CInt(ok("view_candidates")) = 0, "aruanne: loendurid ja raam")
        Dim failed = New DxfSorter.DrawingPrepResult With {.SourcePath = "x.dxf", .ScaleState = "Error", .ErrorText = "short reason", .ErrorDetail = "STACKTRACE"}
        Dim failedReport = JsonSerializer.Serialize(failed.ToReport())
        Require(failedReport.Contains("""error"":""short reason"""), "aruanne: 'error' peab sisaldama põhjust, sai " & failedReport)
        Require(failedReport.Contains("""scale"":null"), "aruanne: teadmata mõõtkava peab olema null, sai " & failedReport)
        Require(Not failedReport.Contains("STACKTRACE"), "aruanne: veajälg ei tohi aruandesse minna, sai " & failedReport)
        Dim warned = New DxfSorter.DrawingPrepResult With {.ScaleState = "Ok", .Scale = 2, .Warnings = {"one", "two"}}
        Require(JsonSerializer.Serialize(warned.ToReport()).Contains("""warnings"":[""one"",""two""]"), "aruanne: hoiatused peavad järgnema")
    End Sub

    ' Ajapiir annab rea, kasutaja katkestus väljub erindina (silla leping: ei viska erindit, v.a kasutaja katkestus).
    Private Sub TimeoutAndCancelChecks(fixtures As String)
        Dim source = Path.Combine(fixtures, "scale6.dxf")
        Dim timedOut = DxfSorter.DrawingPrepAnalysis.Analyze(source, TimeSpan.Zero)
        Require(timedOut.ScaleState = "Error" AndAlso timedOut.ErrorText IsNot Nothing AndAlso timedOut.ErrorText.Contains("katkestati"), "ajapiir: oodatud Error ja 'katkestati', sai " & timedOut.ScaleState & " " & timedOut.ErrorText)
        ' Kavand 5: ajapiiri ületamisel on rea tekst 'analüüs katkestati (ajapiir)'; põhjus (koos minutitega) on ErrorText-is ja aruande 'error' väljal.
        Require(timedOut.TimedOut AndAlso timedOut.ScaleText = "analüüs katkestati (ajapiir)", "ajapiir: ajapiiri tunnus ja mõõtkava veeru tekst, sai " & timedOut.TimedOut.ToString() & " " & timedOut.ScaleText)
        Using timedOutReport = JsonSerializer.SerializeToDocument(timedOut.ToReport())
            Dim reportedError As JsonElement
            Require(timedOutReport.RootElement.TryGetProperty("error", reportedError) AndAlso reportedError.GetString() = timedOut.ErrorText, "ajapiir: aruande 'error' peab sisaldama põhjust, sai " & timedOutReport.RootElement.GetRawText())
        End Using
        Require(timedOut.DimensionRemovalWarning() Is Nothing AndAlso timedOut.SheetText = "—", "ajapiir: tulemust ei tohi analüüsituks pidada")
        Using stopped As New CancellationTokenSource()
            stopped.Cancel()
            For Each limit In New TimeSpan?() {Nothing, TimeSpan.Zero}
                Dim thrown As OperationCanceledException = Nothing
                Dim returned As DxfSorter.DrawingPrepResult = Nothing
                Try
                    returned = DxfSorter.DrawingPrepAnalysis.Analyze(source, limit, stopped.Token)
                Catch ex As OperationCanceledException
                    thrown = ex
                End Try
                Require(thrown IsNot Nothing, "kasutaja katkestus (ajapiir " & If(limit.HasValue, "0", "vaikimisi") & "): peab väljuma OperationCanceledException, sai " & If(returned Is Nothing, "-", returned.ScaleState & " " & returned.ErrorText))
            Next
        End Using
        Dim after = DxfSorter.DrawingPrepAnalysis.Analyze(source)
        Require(after.ScaleState = "Ok", "pärast katkestust peab analüüs edasi töötama, sai " & after.ScaleState & " " & after.ErrorText)
    End Sub

    Private Sub Require(condition As Boolean, message As String)
        If Not condition Then Throw New Exception(message)
    End Sub
End Module
