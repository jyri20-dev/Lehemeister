Imports System.Globalization
Imports System.IO
Imports System.Text.Json
Imports System.Diagnostics
Imports System.Threading
Imports System.Threading.Tasks
Imports Logger = FinestSteelCalculator.App.Wpf.AppLogger

' DrawingPrep (Calculaatori 2.7.27 puhastaja teek) korrastaja sillast: mõõtkava, leht, vaated, hoiatus ja aruande plokk.
' Testjoonised kirjutab DrawingPrep.Regression --write-prep-fixtures (sünteetilised, ACadSharp).
' Silla otsustusloogika (tekstid, hoiatus, aruanne) on kontrollitud käsitsi koostatud tulemustega, ilma fikstuurideta;
' vead, ajapiir ja katkestus ning logi läbiviik on kontrollitud päris failidega. Mahajäetud töö (ajapiir suurel failil)
' ja mõõtkava põhjused aruandes on kontrollitud sünteetiliste failidega.
Module PrepLibraryRegression
    Public Sub Run(fixtures As String)
        BridgeProjectChecks()
        Dim workspacesBefore = WorkspaceFolders()
        For Each name In {"scale6.dwg", "scale6.dxf"}
            Dim r = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, name))
            Require(r.ScaleState = "Ok" AndAlso r.Scale.HasValue AndAlso Math.Abs(r.Scale.Value - 6) < 0.000001, name & ": mõõtkava peab olema Ok ×6, sai " & r.ScaleState & " " & r.ScaleText & " " & r.ErrorText)
            Require(r.Evidence >= 1, name & ": mõõtkaval peab olema tõend")
            Require(r.SheetFrame AndAlso r.TitleBlocks >= 1, name & ": leheraam ja kirjanurk peavad olema leitud")
            Require(r.ViewCandidates <= 1, name & ": ühe vaatega joonisel ei tohi olla vaate valikut")
            Require(r.ScaleText = "✔ ×6", name & ": mõõtkava tekst, sai " & r.ScaleText)
            Require(r.DimensionRemovalWarning() IsNot Nothing AndAlso r.DimensionRemovalWarning().Contains("mõõtkava ×6"), name & ": mõõtude eemaldamine kaotab ×6 tõendi, hoiatus puudub või ei nimeta mõõtkava sõnadega")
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
        RowWarningTable()
        ScaleReasonChecks(fixtures)
        InputAndTimeoutChecks(fixtures)
        TimeoutAndCancelChecks(fixtures)
        AbandonedWorkChecks(fixtures)
        CacheStampChecks(fixtures)
        MissingLibraryCheck(fixtures)
        ' Mahajäetud töö koristab oma kausta alles pärast lõppu: oota, kuni see on tehtud.
        Dim leftovers = WaitForWorkspaces(workspacesBefore)
        Require(leftovers.Count = 0, "analüüs jättis ajutised kaustad alles: " & String.Join(", ", leftovers))
        Console.WriteLine("PASS: DrawingPrep korrastaja sillas: ×6 DWG/DXF, raam, kirjanurk, 3 vaadet, teadmata ja eeldatud mõõtkava, mõõtkava vastuolu põhjus aruandes, PDF '—', viga, tühi tee, aruande plokk, logi läbiviik (" & fixtureChecks.ToString(CultureInfo.InvariantCulture) & " logirida), otsustustabelid, rea hoiatus, ajapiir (ka mahajäetud töö), katkestus, vahemälu aegumine, teegita laps.")
    End Sub

    ' Silla ajutised kaustad (DxfSorter-DrawingPrep\<guid>): pärast analüüsi (ka vea, ajapiiri ja katkestuse korral) ei tohi ükski alles olla.
    Private Function WorkspaceFolders() As HashSet(Of String)
        Dim root = Path.Combine(Path.GetTempPath(), "DxfSorter-DrawingPrep")
        Return If(Directory.Exists(root), New HashSet(Of String)(Directory.GetDirectories(root), StringComparer.OrdinalIgnoreCase), New HashSet(Of String)(StringComparer.OrdinalIgnoreCase))
    End Function

    ' Mahajäetud töö koristab oma kausta alles pärast lõppu (kuni minut); tagastab kaustad, mis siis veel alles on.
    Private Function WaitForWorkspaces(before As HashSet(Of String)) As HashSet(Of String)
        Dim clock = Stopwatch.StartNew()
        Dim leftovers As HashSet(Of String)
        Do
            leftovers = WorkspaceFolders()
            leftovers.ExceptWith(before)
            If leftovers.Count = 0 OrElse clock.Elapsed > TimeSpan.FromSeconds(60) Then Return leftovers
            Thread.Sleep(50)
        Loop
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
            Dim timedOut = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "scale6.dxf"), ExpiredAtOnce)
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
        ' Kuvasümbolid kuuluvad tabeli veergu, mitte lausesse.
        Require(Not text.Contains("✔") AndAlso Not text.Contains("⚠") AndAlso Not text.Contains("✖"), "hoiatus " & label & ": lauses ei tohi olla kuvasümboleid, sai '" & text & "'")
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
        ExpectWarning("Ok ×6", Make("Ok", 6, 2, True, 1, 0), "mõõtkava ×6")
        ExpectWarning("Ok ×0,5", Make("Ok", 0.5, 1, True, 1, 0), "×0,5")
        ExpectWarning("Ok ilma mõõtkavata", Make("Ok", Nothing, 1, True, 1, 0), "mõõtkava ×?")
        ExpectWarning("Check ×1", Make("Check", 1, 2, True, 1, 0), "mõõtkava vajab kontrolli (×1)")
        ExpectWarning("Check ilma mõõtkavata", Make("Check", Nothing, 1, True, 1, 0), "mõõtkava vajab kontrolli.")
        ExpectWarning("Assumed ×1 tõenditega", Make("Assumed", 1, 1, True, 1, 0), "mõõtkava ×1 on eeldatud")
        ExpectWarning("Conflict", Make("Conflict", Nothing, 2, True, 1, 0), "mõõtkava on vastuolus")
        ExpectWarning("Unknown tõenditega", Make("Unknown", Nothing, 1, True, 1, 0), "mõõtkava on teadmata")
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

    ' Kavand 4.1: hoiatus tabeli real ainult siis, kui rida on kasutatav, "Eemalda mõõdud" on sees ja plaan eemaldab tegelikult mõõte.
    Private Sub RowWarningTable()
        Dim six = Make("Ok", 6, 2, True, 1, 0)
        Dim expected = six.DimensionRemovalWarning()
        Require(expected IsNot Nothing, "rea hoiatus: ×6 tõendiga joonisel peab hoiatus olema")
        Require(six.RowDimensionWarning(5, True, 3) = expected, "rea hoiatus: kasutatav rida, mõõdud sees ja eemaldatavad: hoiatus peab olema")
        Require(six.RowDimensionWarning(0, True, 3) Is Nothing, "rea hoiatus: 'Muuda valikuid' real (alles 0) hoiatust ei tohi olla, sest faili ei salvestata")
        Require(six.RowDimensionWarning(5, False, 3) Is Nothing, "rea hoiatus: 'Eemalda mõõdud' väljas: hoiatust ei tohi olla")
        Require(six.RowDimensionWarning(5, True, 0) Is Nothing, "rea hoiatus: plaan ei eemalda ühtegi mõõtu: hoiatust ei tohi olla")
        Require(Make("Ok", 1, 2, True, 1, 0).RowDimensionWarning(5, True, 3) Is Nothing, "rea hoiatus: Ok ×1 joonisel pole midagi kaotada")
        Dim views = Make("Ok", 6, 4, True, 1, 3)
        Require(views.RowDimensionWarning(1, True, 1) = views.DimensionRemovalWarning() AndAlso views.RowDimensionWarning(0, True, 1) Is Nothing, "rea hoiatus: mitme vaatega joonis järgib samu reegleid")
    End Sub

    Private Function Reasons(r As DxfSorter.DrawingPrepResult, part As String) As Integer
        Return r.Warnings.Where(Function(w) w.Contains(part)).Count()
    End Function

    ' Aruande mõõtkava on see, mida tabel näitab (eeldatud = 1), ja mõõtkava põhjused jõuavad hoiatustesse ühe korra.
    Private Sub ScaleReasonChecks(fixtures As String)
        Dim assumed = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "assumed.dxf"))
        Require(assumed.ScaleState = "Assumed" AndAlso assumed.Evidence = 0, "assumed.dxf: mõõtkava peab olema eeldatud ja tõenditeta, sai " & assumed.ScaleState & " " & assumed.ErrorText)
        Require(assumed.Scale.HasValue AndAlso Math.Abs(assumed.Scale.Value - 1) < 0.000001 AndAlso assumed.ScaleText = "⚠ ×1 eeldatud", "assumed.dxf: tabel näitab ×1 eeldatud, aruande mõõtkava peab olema 1, sai " & If(assumed.Scale.HasValue, assumed.Scale.Value.ToString(CultureInfo.InvariantCulture), "puudub"))
        Dim assumedReport = JsonSerializer.Serialize(assumed.ToReport())
        Require(assumedReport.Contains("""scale_state"":""Assumed"",""scale"":1,"), "assumed.dxf: aruandes peab olema ""scale"":1, sai " & assumedReport)
        Require(assumed.DimensionRemovalWarning() Is Nothing, "assumed.dxf: mõõtudeta joonisel pole midagi kaotada")

        Dim conflict = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "conflict.dxf"))
        Require(conflict.ScaleState = "Conflict" AndAlso conflict.Evidence > 0 AndAlso Not conflict.Scale.HasValue, "conflict.dxf: mõõtkava peab olema vastuolus, tõenditega ja ilma mõõtkavata, sai " & conflict.ScaleState & " " & conflict.ErrorText)
        Require(Reasons(conflict, "erineva mõõtkava") = 1, "conflict.dxf: mõõtkava põhjus peab olema hoiatustes täpselt üks kord, sai " & String.Join(" | ", conflict.Warnings))
        Require(conflict.Warnings.Distinct().Count() = conflict.Warnings.Count, "conflict.dxf: hoiatused ei tohi korduda, sai " & String.Join(" | ", conflict.Warnings))
        Dim conflictReport = conflict.ToReport()
        Require(DirectCast(conflictReport("warnings"), IEnumerable(Of String)).Any(Function(w) w.Contains("erineva mõõtkava")) AndAlso JsonSerializer.Serialize(conflictReport).Contains("""scale"":null"), "conflict.dxf: aruandes peab olema mõõtkava põhjus ja ""scale"":null")
        Dim conflictWarning = conflict.DimensionRemovalWarning()
        Require(conflictWarning IsNot Nothing AndAlso conflictWarning.Contains("mõõtkava on vastuolus"), "conflict.dxf: mõõtude eemaldamise hoiatus peab ütlema sõnadega 'mõõtkava on vastuolus', sai '" & conflictWarning & "'")

        Dim six = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "scale6.dxf"))
        Require(six.Warnings.Distinct().Count() = six.Warnings.Count, "scale6.dxf: hoiatused ei tohi korduda, sai " & String.Join(" | ", six.Warnings))
    End Sub

    ' Tühi tee, kehtetu ajapiir ja ajapiiri tekst: silla leping on "ei viska erindit", ajapiir <= 0 tähendab vaikimisi ajapiiri.
    Private Sub InputAndTimeoutChecks(fixtures As String)
        For Each missing In New String() {Nothing, "", "   "}
            Dim r = DxfSorter.DrawingPrepAnalysis.Analyze(missing)
            Require(r.ScaleState = "Error" AndAlso r.ErrorText = "faili tee puudub" AndAlso Not r.TimedOut AndAlso r.SourcePath = "", "tühi tee '" & If(missing, "Nothing") & "': peab andma Error-tulemuse 'faili tee puudub', sai " & r.ScaleState & " " & r.ErrorText)
            Require(r.ScaleText = "analüüs ebaõnnestus" AndAlso r.SheetText = "—" AndAlso r.DimensionRemovalWarning() Is Nothing, "tühi tee: rida näitab 'analüüs ebaõnnestus' ja hoiatust ei ole")
            Require(Not DxfSorter.DrawingPrepAnalysis.IsAnalyzable(missing), "IsAnalyzable: tühi tee ei tohi olla analüüsitav")
        Next
        Dim defaultLimit = DxfSorter.DrawingPrepAnalysis.DefaultTimeout
        Require(DxfSorter.DrawingPrepAnalysis.EffectiveTimeout(Nothing) = defaultLimit, "ajapiir puudub: vaikimisi ajapiir")
        For Each invalid In New TimeSpan() {TimeSpan.Zero, TimeSpan.FromSeconds(-5), Timeout.InfiniteTimeSpan}
            Require(DxfSorter.DrawingPrepAnalysis.EffectiveTimeout(invalid) = defaultLimit, "ajapiir " & invalid.ToString() & ": peab tähendama vaikimisi ajapiiri")
        Next
        Require(DxfSorter.DrawingPrepAnalysis.EffectiveTimeout(TimeSpan.FromSeconds(30)) = TimeSpan.FromSeconds(30), "ajapiir 30 s jääb samaks")
        Require(DxfSorter.DrawingPrepAnalysis.EffectiveTimeout(TimeSpan.MaxValue) = TimeSpan.FromHours(24), "liiga pikk ajapiir piiratakse ööpäevaga")
        ' Kehtetu ajapiir ei tohi analüüsi katkestada ega viskada: fail analüüsitakse vaikimisi ajapiiriga.
        For Each invalid In New TimeSpan() {TimeSpan.Zero, TimeSpan.FromSeconds(-5), Timeout.InfiniteTimeSpan, TimeSpan.MaxValue}
            Dim r = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "scale6.dxf"), invalid)
            Require(r.ScaleState = "Ok" AndAlso Not r.TimedOut, "ajapiir " & invalid.ToString() & ": analüüs peab õnnestuma, sai " & r.ScaleState & " " & r.ErrorText)
        Next
        ' Ajapiiri tekst: täisminutid minutites, alla minuti sekundites, alla sekundi millisekundites.
        Dim expected As New Dictionary(Of TimeSpan, String) From {
            {TimeSpan.FromMinutes(3), "3 min"}, {TimeSpan.FromMinutes(1), "1 min"}, {TimeSpan.FromMinutes(120), "120 min"},
            {TimeSpan.FromSeconds(90), "90 s"}, {TimeSpan.FromSeconds(30), "30 s"}, {TimeSpan.FromSeconds(1), "1 s"}, {TimeSpan.FromMilliseconds(200), "200 ms"},
            {TimeSpan.FromTicks(1), "1 ms"}
        }
        For Each item In expected
            Dim actual = DxfSorter.DrawingPrepAnalysis.TimeoutText(item.Key)
            Require(actual = item.Value, "ajapiiri tekst " & item.Key.ToString() & ": oodatud '" & item.Value & "', sai '" & actual & "'")
        Next
    End Sub

    ' Suur fail: sünteetilise joonise koopia, millele on lisatud palju lahtisi jooni (lugemine võtab sekundeid); poison = vigane rida lõpus, mille lugeja leiab alles pärast ajapiiri.
    ' padding = kommentaaripaaride (999) arv 0/EOF-i järel: netDxf lõpetab lugemise EOF-il, nii et joonis ja lugeja viga jäävad samaks, aga
    ' eelkontroll (DxfStructureCheck.Verify) jagab kogu faili ridadeks ja kestab kauem.
    Private Function WriteLargeDxf(source As String, target As String, extraLines As Integer, poison As Boolean, Optional padding As Integer = 0) As String
        Dim lines = File.ReadAllLines(source).ToList()
        Dim entities = lines.FindIndex(Function(line) line.Trim() = "ENTITIES")
        Dim endsection = lines.FindIndex(entities, Function(line) line.Trim() = "ENDSEC")
        Require(entities >= 0 AndAlso endsection > entities, "suur DXF: ENTITIES-sektsiooni ei leitud failist " & source)
        Dim extra As New List(Of String)
        For i = 0 To extraLines - 1
            Dim x = (5000 + (i Mod 500) * 3).ToString(CultureInfo.InvariantCulture), y = (5000 + (i \ 500) * 3).ToString(CultureInfo.InvariantCulture)
            Dim x2 = (5001 + (i Mod 500) * 3).ToString(CultureInfo.InvariantCulture), y2 = (5001 + (i \ 500) * 3).ToString(CultureInfo.InvariantCulture)
            extra.AddRange({"  0", "LINE", "  8", "0", " 10", x, " 20", y, " 30", "0", " 11", x2, " 21", y2, " 31", "0"})
        Next
        ' Struktuurilt korrektne (eelkontroll DxfStructureCheck laseb läbi), aga lugejale vigane: koordinaat ei ole arv.
        If poison Then extra.AddRange({"  0", "LINE", " 10", "abc", " 20", "0"})
        ' Ridade "  0" enne ENDSEC-i jääb lisatud ridade järele.
        lines.InsertRange(endsection - 1, extra)
        If padding > 0 Then
            Dim eof = lines.FindLastIndex(Function(line) line.Trim() = "EOF")
            Require(eof > endsection, "suur DXF: 0/EOF-i ei leitud failist " & source)
            lines.InsertRange(eof + 1, Enumerable.Repeat({"999", "-"}, padding).SelectMany(Function(pair) pair))
        End If
        File.WriteAllLines(target, lines)
        Return target
    End Function

    ' M3: lugejad (netDxf, ACadSharp) ei kontrolli tühistust. Ajapiir peab ootamise lõpetama ka siis, kui töö käib edasi, ja mahajäetud töö viga ei tohi jääda jälgimata.
    Private Sub AbandonedWorkChecks(fixtures As String)
        Dim scratch = Path.Combine(Path.GetTempPath(), "prep-checks-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(scratch)
        Dim handler As EventHandler(Of UnobservedTaskExceptionEventArgs) = Nothing
        Dim unobserved As New List(Of String)
        Try
            Dim large = WriteLargeDxf(Path.Combine(fixtures, "scale6.dxf"), Path.Combine(scratch, "suur.dxf"), 30000, False)
            Dim poisoned = WriteLargeDxf(Path.Combine(fixtures, "scale6.dxf"), Path.Combine(scratch, "suur-vigane.dxf"), 30000, True, 2000000)
            Dim limit = TimeSpan.FromMilliseconds(30)
            ' Eeltingimus mahajäetud töö valvele (allpool): vale järjekorra korral (ajapiiri kell enne eelkontrolli) tühistab kell töö enne
            ' käivitamist ainult siis, kui eelkontroll kestab kauem kui ajapiir koos taimeri sammuga (~16 ms). Lühim kolmest mõõtmisest peab
            ' ületama ajapiiri vähemalt 50 ms-ga, muidu sõltuks valve juhusest (E2 ülesande 5 ülevaatuse leid I2).
            Dim fastest = TimeSpan.MaxValue
            For i = 1 To 3
                Dim clock = Stopwatch.StartNew()
                DxfSorter.DxfStructureCheck.Verify(File.ReadAllBytes(poisoned))
                If clock.Elapsed < fastest Then fastest = clock.Elapsed
            Next
            Require(fastest > limit + TimeSpan.FromMilliseconds(50), "vigane suur fail: eelkontroll peab kestma üle " & (limit + TimeSpan.FromMilliseconds(50)).TotalMilliseconds.ToString(CultureInfo.InvariantCulture) & " ms, et valve tabaks vale järjekorra, kestis " & fastest.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) & " ms (suurenda EOF-i järel olevat täidet)")
            ' Suur terve fail: kogu analüüs võtab sekundeid, ajapiir 30 ms peab rea tagastama ajapiiri tulemusena, mitte ootama töö lõppu (Ok).
            Dim timedOut = DxfSorter.DrawingPrepAnalysis.Analyze(large, limit)
            Require(timedOut.TimedOut AndAlso timedOut.ScaleState = "Error" AndAlso timedOut.ErrorText = "analüüs katkestati (ajapiir 30 ms)", "suur fail: ajapiir 30 ms peab lõpetama ootamise, sai " & timedOut.ScaleState & " " & timedOut.ErrorText)
            ' Vigane fail: lugeja kukub pärast ajapiiri; see erind peab olema jälgitud (muidu UnobservedTaskException).
            Dim before = WorkspaceFolders()
            For i = 1 To 3
                GC.Collect() : GC.WaitForPendingFinalizers()
            Next
            handler = Sub(sender As Object, e As UnobservedTaskExceptionEventArgs)
                          SyncLock unobserved
                              unobserved.Add(e.Exception.GetBaseException().Message)
                          End SyncLock
                          e.SetObserved()
                      End Sub
            AddHandler TaskScheduler.UnobservedTaskException, handler
            ' Mahajäetud töö peab päriselt käivituma (teek loob ajutise tööruumi), muidu läbiks see kontroll tühjalt: ajapiiri kell
            ' hakkab jooksma alles pärast eelkontrolli (E2 kava ülevaatuse leid B2). Eeltingimuse tõttu ei teki vale järjekorra korral tööruumi kunagi.
            Dim root = Path.Combine(Path.GetTempPath(), "DxfSorter-DrawingPrep")
            Directory.CreateDirectory(root)
            Dim started = 0
            Dim abandoned As DxfSorter.DrawingPrepResult
            Using watcher As New FileSystemWatcher(root) With {.NotifyFilter = NotifyFilters.DirectoryName}
                AddHandler watcher.Created, Sub(sender, e) Interlocked.Increment(started)
                watcher.EnableRaisingEvents = True
                abandoned = DxfSorter.DrawingPrepAnalysis.Analyze(poisoned, limit)
                Dim waiting = Stopwatch.StartNew()
                While Volatile.Read(started) = 0 AndAlso waiting.Elapsed < TimeSpan.FromSeconds(10)
                    Thread.Sleep(20)
                End While
            End Using
            Require(abandoned.TimedOut AndAlso abandoned.ScaleState = "Error", "vigane suur fail: ajapiir 30 ms peab lõpetama ootamise enne lugeja viga, sai " & abandoned.ScaleState & " " & abandoned.ErrorText)
            Require(Volatile.Read(started) >= 1, "vigane suur fail: mahajäetud töö peab käivituma (teek loob tööruumi), aga tööruumi ei tekkinud")
            ' Ilma ajapiirita kukub sama fail lugejas (mitte eelkontrollis): mahajäetud töö lõpeb seega veaga, mida Release jälgib.
            Dim direct = DxfSorter.DrawingPrepAnalysis.Analyze(poisoned)
            Require(direct.ScaleState = "Error" AndAlso Not direct.TimedOut AndAlso Not direct.ErrorText.Contains(DxfSorter.DxfStructureCheck.IncompleteText), "vigane suur fail peab lugejas kukkuma, sai " & direct.ScaleState & " " & direct.ErrorText)
            Dim leftovers = WaitForWorkspaces(before)
            Require(leftovers.Count = 0, "vigane suur fail: mahajäetud töö ajutine kaust peab pärast töö lõppu kaduma, alles: " & String.Join(", ", leftovers))
            For i = 1 To 5
                GC.Collect() : GC.WaitForPendingFinalizers()
                Thread.Sleep(20)
            Next
            SyncLock unobserved
                Require(unobserved.Count = 0, "mahajäetud töö viga jäi jälgimata (UnobservedTaskException): " & String.Join(" | ", unobserved))
            End SyncLock
        Finally
            If handler IsNot Nothing Then RemoveHandler TaskScheduler.UnobservedTaskException, handler
            Try
                Directory.Delete(scratch, True)
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        End Try
    End Sub

    ' Ajapiir annab rea, kasutaja katkestus väljub erindina (silla leping: ei viska erindit, v.a kasutaja katkestus).
    Private Sub TimeoutAndCancelChecks(fixtures As String)
        Dim source = Path.Combine(fixtures, "scale6.dxf")
        Dim timedOut = DxfSorter.DrawingPrepAnalysis.Analyze(source, ExpiredAtOnce)
        Require(timedOut.ScaleState = "Error" AndAlso timedOut.ErrorText IsNot Nothing AndAlso timedOut.ErrorText.Contains("katkestati"), "ajapiir: oodatud Error ja 'katkestati', sai " & timedOut.ScaleState & " " & timedOut.ErrorText)
        Require(timedOut.ErrorText = "analüüs katkestati (ajapiir 1 ms)", "ajapiir: põhjus nimetab ajapiiri, sai '" & timedOut.ErrorText & "'")
        ' Kavand 5: ajapiiri ületamisel on rea tekst 'analüüs katkestati (ajapiir)'; põhjus (koos minutitega) on ErrorText-is ja aruande 'error' väljal.
        Require(timedOut.TimedOut AndAlso timedOut.ScaleText = "analüüs katkestati (ajapiir)", "ajapiir: ajapiiri tunnus ja mõõtkava veeru tekst, sai " & timedOut.TimedOut.ToString() & " " & timedOut.ScaleText)
        Using timedOutReport = JsonSerializer.SerializeToDocument(timedOut.ToReport())
            Dim reportedError As JsonElement
            Require(timedOutReport.RootElement.TryGetProperty("error", reportedError) AndAlso reportedError.GetString() = timedOut.ErrorText, "ajapiir: aruande 'error' peab sisaldama põhjust, sai " & timedOutReport.RootElement.GetRawText())
        End Using
        Require(timedOut.DimensionRemovalWarning() Is Nothing AndAlso timedOut.SheetText = "—", "ajapiir: tulemust ei tohi analüüsituks pidada")
        Using stopped As New CancellationTokenSource()
            stopped.Cancel()
            For Each limit In New TimeSpan?() {Nothing, ExpiredAtOnce}
                Dim thrown As OperationCanceledException = Nothing
                Dim returned As DxfSorter.DrawingPrepResult = Nothing
                Try
                    returned = DxfSorter.DrawingPrepAnalysis.Analyze(source, limit, stopped.Token)
                Catch ex As OperationCanceledException
                    thrown = ex
                End Try
                Require(thrown IsNot Nothing, "kasutaja katkestus (ajapiir " & If(limit.HasValue, "aegunud", "vaikimisi") & "): peab väljuma OperationCanceledException, sai " & If(returned Is Nothing, "-", returned.ScaleState & " " & returned.ErrorText))
            Next
        End Using
        Dim after = DxfSorter.DrawingPrepAnalysis.Analyze(source)
        Require(after.ScaleState = "Ok", "pärast katkestust peab analüüs edasi töötama, sai " & after.ScaleState & " " & after.ErrorText)
    End Sub

    ' Alla millisekundi pikkune ajapiir on kohe läbi (TimeSpan.Zero tähendab vaikimisi ajapiiri).
    Private ReadOnly ExpiredAtOnce As TimeSpan = TimeSpan.FromTicks(1)

    ' Puhastaja analüüsi vahemälu aegub, kui algfaili suurus või muutmisaeg muutub (DrawingCleanerForm küsib IsCurrent).
    Private Sub CacheStampChecks(fixtures As String)
        Dim copy = Path.Combine(Path.GetTempPath(), "prep-stamp-" & Guid.NewGuid().ToString("N") & ".dxf")
        File.Copy(Path.Combine(fixtures, "scale6.dxf"), copy)
        Try
            Dim first = DxfSorter.DrawingPrepAnalysis.Analyze(copy)
            Require(first.IsCurrent() AndAlso first.SourceLength = New FileInfo(copy).Length, "värske analüüs peab kehtima")
            File.SetLastWriteTimeUtc(copy, first.SourceWriteTimeUtc.AddMinutes(1))
            Require(Not first.IsCurrent(), "muutmisaja muutus peab analüüsi aegunuks tegema")
            Dim second = DxfSorter.DrawingPrepAnalysis.Analyze(copy)
            Require(second.IsCurrent(), "uus analüüs peab kehtima")
            File.AppendAllText(copy, "999" & vbLf & "lisarida" & vbLf)
            File.SetLastWriteTimeUtc(copy, second.SourceWriteTimeUtc)
            Require(Not second.IsCurrent(), "suuruse muutus samal muutmisajal peab analüüsi aegunuks tegema")
            File.Delete(copy)
            Require(Not second.IsCurrent(), "kustutatud faili analüüs ei kehti")
            Require(Not DxfSorter.DrawingPrepAnalysis.Analyze("").IsCurrent(), "tühja tee tulemus ei kehti")
        Finally
            If File.Exists(copy) Then File.Delete(copy)
        End Try
    End Sub

    ' Puhastaja ei tohi kukkuda, kui DrawingPrep.Core.dll ei laadi: sama kontrollprogramm jookseb koopiast, kust teek
    ' ja deps.json (mis teeki nõuaks) on eemaldatud; analüüs peab andma rea vea ja LogSink ei tohi visata.
    Private Sub MissingLibraryCheck(fixtures As String)
        Dim copy = Path.Combine(Path.GetTempPath(), "prep-missing-library-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(copy)
        Try
            For Each file In Directory.GetFiles(AppContext.BaseDirectory)
                Dim name = Path.GetFileName(file)
                If name.Equals("DrawingPrep.Core.dll", StringComparison.OrdinalIgnoreCase) OrElse name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase) Then Continue For
                IO.File.Copy(file, Path.Combine(copy, name))
            Next
            Dim host = Path.Combine(copy, "DxfSorter.Checks.exe")
            Dim start As ProcessStartInfo
            If IO.File.Exists(host) Then
                start = New ProcessStartInfo(host)
            Else
                start = New ProcessStartInfo("dotnet")
                start.ArgumentList.Add(Path.Combine(copy, "DxfSorter.Checks.dll"))
            End If
            start.ArgumentList.Add("--prep-missing-library")
            start.ArgumentList.Add(Path.Combine(fixtures, "scale6.dxf"))
            start.UseShellExecute = False : start.CreateNoWindow = True
            start.RedirectStandardOutput = True : start.RedirectStandardError = True
            Using child = Process.Start(start)
                Dim output = child.StandardOutput.ReadToEndAsync(), errors = child.StandardError.ReadToEndAsync()
                If Not child.WaitForExit(120000) Then
                    child.Kill(True)
                    Throw New Exception("teegita kontroll ei lõppenud 2 minutiga")
                End If
                Require(child.ExitCode = 0 AndAlso output.Result.Contains("PASS: DrawingPrep teegita"), "teegita puhastaja analüüs peab andma rea vea, exit " & child.ExitCode.ToString(CultureInfo.InvariantCulture) & ": " & output.Result & errors.Result)
            End Using
        Finally
            Try
                Directory.Delete(copy, True)
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        End Try
    End Sub

    Private Sub Require(condition As Boolean, message As String)
        If Not condition Then Throw New Exception(message)
    End Sub

    ' E3a: sild on eraldi projektis DxfSorter.Prep, nii et Calculaator saab hiljem kasutada DxfSorter.Core eraldajat ilma teise DrawingPrep.Core
    ' koopiata (E4 nõue §6). Projektifaili kontroll jookseb, kui kontroll käivitatakse lähtekoodi kaustast (dotnet run, CI).
    Private Sub BridgeProjectChecks()
        Require(GetType(DxfSorter.DrawingPrepAnalysis).Assembly.GetName().Name = "DxfSorter.Prep", "DrawingPrepAnalysis peab olema projektis DxfSorter.Prep")
        Require(Not GetType(DxfSorter.Drawing).Assembly.GetReferencedAssemblies().Any(Function(name) name.Name = "DrawingPrep.Core"), "DxfSorter.Core ei tohi viidata DrawingPrep.Core-ile")
        Dim folder = New DirectoryInfo(AppContext.BaseDirectory)
        While folder IsNot Nothing AndAlso Not File.Exists(Path.Combine(folder.FullName, "DxfSorter.sln"))
            folder = folder.Parent
        End While
        If folder Is Nothing Then Return
        Dim project = File.ReadAllText(Path.Combine(folder.FullName, "DxfSorter.Core", "DxfSorter.Core.vbproj"))
        Require(Not project.Contains("DrawingPrep", StringComparison.OrdinalIgnoreCase), "DxfSorter.Core.vbproj ei tohi viidata DrawingPrep teegile (sild on DxfSorter.Prep-is)")
    End Sub
End Module
