Imports System.Globalization
Imports System.IO
Imports netDxf
Imports DxfSorter.Checks.CutPartChecks

' E3a: lõikedetaili tabeli rea reeglid (CutPartRow, Calculaatori 2.7.27 BatchDrawingRow): olekud ja värvid, käsitsi mõõtkava ja laius,
' kinnitus, vaate valik ja „Märgi kõik kasutatavad“ ainult rohelistele.
Module CutPartRowRegression
    Public Sub Run(fixtures As String)
        Check("Rida: 1:6 on roheline, käsitsi mõõtkava tühistab kinnituse", Sub() RowScale6(fixtures))
        Check("Rida: vaate valik (sinine), linnuke keelatud, valik kinnitab rohelise rea", Sub() RowThreeViews(fixtures))
        Check("Rida: Märgi kõik kasutatavad märgib ainult rohelised", Sub() RowMarkUsable(fixtures))
        Check("Rida: kollane, punane, mitu detaili ja valiku viga käsitsi tulemusega", AddressOf RowLevelTable)
        Check("Rida: arvu lugemine (12,5 = 12.5, mm, ×)", AddressOf ParseNumbers)
    End Sub

    Private Function RowFor(path As String) As DxfSorter.CutPartRow
        Dim row As New DxfSorter.CutPartRow(path)
        row.Assign(DxfSorter.DrawingPrepAnalysis.Analyze(path))
        Return row
    End Function

    Private Sub RowScale6(fixtures As String)
        Dim row = RowFor(Path.Combine(fixtures, "scale6.dxf"))
        Require(row.Level = DxfSorter.CutPartLevel.Ok AndAlso row.LevelSymbol = "✔", "1:6 peab olema roheline, sai " & row.Level.ToString() & " " & row.Status)
        Require(Near(row.RealWidth, 100, 0.001) AndAlso Near(row.Scale, 6, 0.0001) AndAlso row.ScaleText = "6" AndAlso row.SizeText = "100 × 50", "päris 100 × 50 mm ×6, sai " & row.SizeText & " ×" & row.ScaleText)
        Require(row.IsUsable AndAlso row.CanExport AndAlso Not row.Reviewed, "kasutatav, kuid kinnitamata")
        Dim reason As String = Nothing
        Require(row.TrySetReviewed(True, reason) AndAlso row.Reviewed, "rohelise rea saab kinnitada")
        row.SetScaleText("×5")
        Require(Not row.Reviewed AndAlso row.ScaleEdited, "käsitsi mõõtkava tühistab kinnituse")
        Require(row.Status.StartsWith("Mõõtkava käsitsi: ×5 → päris 83.3 × 41.7 mm.", StringComparison.Ordinal), "rida 'Mõõtkava käsitsi', sai " & row.Status)
        Require(row.Level = DxfSorter.CutPartLevel.Ok AndAlso Near(row.RealWidth, 500 / 6, 0.001), "käsitsi mõõtkavaga roheline, laius 83,33")
        row.SetRealWidthText("120,5 mm")
        Require(Near(row.RealWidth, 120.5) AndAlso Near(row.Scale, 120.5 / (100 / 6), 0.0001), "tegelik laius arvutab mõõtkava")
        row.SetRealWidthText("")
        Require(row.Level = DxfSorter.CutPartLevel.Error AndAlso Not row.CanExport AndAlso Not row.TrySetReviewed(True, reason), "tühjendatud laius: punane, kinnitada ei saa")
        Try
            row.SetScaleText("1.000,5")
            Throw New Exception("kahe eraldajaga arv peab andma ArgumentException-i")
        Catch ex As ArgumentException
        End Try
    End Sub

    Private Sub RowThreeViews(fixtures As String)
        Dim row = RowFor(Path.Combine(fixtures, "three-views.dwg"))
        Require(row.Level = DxfSorter.CutPartLevel.Choose AndAlso row.NeedsViewChoice AndAlso row.LevelSymbol = "⇄", "kolm vaadet: sinine, sai " & row.Level.ToString())
        Require(row.Status.StartsWith("VAJAB VAATE VALIKUT.", StringComparison.Ordinal) AndAlso row.Detail.Contains("Vaade 3 ("), "olekus ja vihjes on vaated: " & row.Status)
        Require(row.ScaleText = "" AndAlso row.RealWidthText = "" AndAlso row.SizeText = "vali vaade", "valikut ootav rida ei näita oletust")
        Dim reason As String = Nothing
        Require(Not row.TrySetReviewed(True, reason) AndAlso reason.Contains("Vali vaade"), "vaate valikut ootavat rida ei saa kinnitada")
        Try
            row.SetScaleText("2")
            Throw New Exception("vaate valikut ootaval real ei saa mõõtkava sisestada")
        Catch ex As InvalidOperationException
        End Try
        row.ChooseView(1)
        Require(Not row.NeedsViewChoice AndAlso row.Result.ActiveView = 1, "vaade 2 valitud")
        Require(row.Reviewed = row.IsUsable, "valik kinnitab rea ainult rohelisena")
        Dim wasReviewed = row.Reviewed
        row.ChooseView(2)
        Require(row.Result.ActiveView = 2 AndAlso row.Reviewed = row.IsUsable, "uus valik arvutab kinnituse uuesti (enne " & wasReviewed.ToString() & ")")
    End Sub

    Private Sub RowMarkUsable(fixtures As String)
        Dim rows = {"scale6.dxf", "three-views.dwg", "unitless.dxf", "assumed.dxf", "conflict.dxf"}.Select(Function(name) RowFor(Path.Combine(fixtures, name))).ToList()
        Dim text = DxfSorter.CutPartRow.MarkUsable(rows, True)
        Require(rows(0).Reviewed AndAlso rows.Skip(1).All(Function(r) Not r.Reviewed), "märgitud ainult roheline 1:6: " & String.Join(", ", rows.Select(Function(r) r.Name & "=" & r.Level.ToString() & "/" & r.Reviewed.ToString())))
        Require(rows(2).ScaleBlocked AndAlso rows(2).Level = DxfSorter.CutPartLevel.Error, "ühikuta joonis: mõõtkava teadmata (punane), sai " & rows(2).Level.ToString() & " " & rows(2).Result.ScaleState)
        Require(rows(3).NeedsLook AndAlso rows(3).Level = DxfSorter.CutPartLevel.Warn, "eeldatud ×1: kollane")
        Require(rows(4).ScaleBlocked AndAlso rows(4).Level = DxfSorter.CutPartLevel.Error, "vastuolu: punane")
        Require(text.StartsWith("Märgitud 1/5 rohelist faili.", StringComparison.Ordinal) AndAlso text.Contains("1 vajab vaate valikut") AndAlso text.Contains("2 mõõtkava on teadmata") AndAlso text.Contains("1 kollast"), "olekurida: " & text)
        Require(DxfSorter.CutPartRow.MarkUsable(rows, False) = "Kõigi failide märgistus eemaldatud." AndAlso rows.All(Function(r) Not r.Reviewed), "märkide eemaldamine")
        Dim reason As String = Nothing
        Require(rows(3).TrySetReviewed(True, reason) AndAlso rows(3).Reviewed, "kollase rea märgib operaator ise")
    End Sub

    ' Tulemused käsitsi: teegita, et kontrollida reegleid, mida fikstuurid ei kata (mitu detaili, valiku viga, vihjeteta joonis, analüüsi viga).
    ' fills: päris laiuse võib mõõtkavast täita (vaikimisi nagu otsus); False otsusega joonisel = mitte-mm fail, kus mõõtkava on teada, laius mitte.
    Private Function Made(state As String, Optional parts As Integer = 1, Optional problem As String = Nothing, Optional decision As Boolean = True, Optional unitsKnown As Boolean = True, Optional fills As Boolean? = Nothing) As DxfSorter.DrawingPrepResult
        Dim square As IReadOnlyList(Of Vector2) = {New Vector2(0, 0), New Vector2(10, 0), New Vector2(10, 5), New Vector2(0, 5)}
        Return New DxfSorter.DrawingPrepResult With {.SourcePath = "x.dxf", .ScaleState = state, .Scale = If(state = "Ok" OrElse state = "Check", 2.0, If(state = "Assumed", 1.0, CType(Nothing, Double?))),
            .HasScaleDecision = decision, .FillsRealSize = If(fills, decision), .UnitsKnown = unitsKnown, .PartCount = parts, .SelectionProblem = problem,
            .Contours = {New DxfSorter.PrepContour With {.Id = 0, .Selected = True, .Area = 50, .Points = square}}}
    End Function

    Private Sub RowLevelTable()
        Dim cases = {
            (Made("Ok"), DxfSorter.CutPartLevel.Ok, 20.0),
            (Made("Check"), DxfSorter.CutPartLevel.Warn, 20.0),
            (Made("Assumed"), DxfSorter.CutPartLevel.Warn, 10.0),
            (Made("Conflict"), DxfSorter.CutPartLevel.Error, 0.0),
            (Made("Unknown"), DxfSorter.CutPartLevel.Error, 0.0),
            (Made("Ok", parts:=2), DxfSorter.CutPartLevel.Warn, 20.0),
            (Made("Ok", problem:="Valitud kontuurid lõikuvad"), DxfSorter.CutPartLevel.Error, 20.0),
            (Made("Unknown", decision:=False), DxfSorter.CutPartLevel.Neutral, 10.0),
            (Made("Unknown", decision:=False, unitsKnown:=False), DxfSorter.CutPartLevel.Error, 0.0),
            (Made("Ok", fills:=False), DxfSorter.CutPartLevel.Error, 0.0),
            (Made("Check", fills:=False), DxfSorter.CutPartLevel.Error, 0.0),
            (Made("Ok", parts:=0), DxfSorter.CutPartLevel.Error, 20.0)}
        For Each c In cases
            Dim row As New DxfSorter.CutPartRow("x.dxf")
            row.Assign(c.Item1)
            Require(row.Level = c.Item2 AndAlso Near(row.RealWidth, c.Item3), c.Item1.ScaleState & "/" & c.Item1.PartCount.ToString() & "/" & If(c.Item1.SelectionProblem, "-") & "/" & c.Item1.HasScaleDecision.ToString() & "/" & c.Item1.FillsRealSize.ToString() & ": oodati " & c.Item2.ToString() & " " & c.Item3.ToString(CultureInfo.InvariantCulture) & ", sai " & row.Level.ToString() & " " & row.RealWidth.ToString(CultureInfo.InvariantCulture))
            Require(row.IsUsable = (c.Item2 = DxfSorter.CutPartLevel.Ok), c.Item1.ScaleState & ": IsUsable ainult rohelisel")
        Next
        Dim failed As New DxfSorter.CutPartRow("x.dxf")
        failed.Assign(New DxfSorter.DrawingPrepResult With {.SourcePath = "x.dxf", .ScaleState = "Error", .ErrorText = "katki"})
        Require(failed.Level = DxfSorter.CutPartLevel.Error AndAlso failed.Status.Contains("katki") AndAlso Not failed.CanExport, "analüüsi viga: punane põhjusega")
        Dim pdf As New DxfSorter.CutPartRow("x.pdf")
        pdf.Assign(New DxfSorter.DrawingPrepResult With {.SourcePath = "x.pdf", .ScaleState = "NotApplicable"})
        Require(pdf.Level = DxfSorter.CutPartLevel.Error AndAlso pdf.Status.Contains("DXF- või DWG-algfaili"), "PDF: punane põhjusega")
        Dim two As New DxfSorter.CutPartRow("x.dxf")
        two.Assign(Made("Ok", parts:=2))
        two.SetScaleText("3")
        Require(two.Level = DxfSorter.CutPartLevel.Warn, "mitu detaili jääb käsitsi mõõtkavaga kollaseks")

        ' Mitte-mm fail (mõõtkava otsus Ok/Check, päris laiust ei täideta): punane põhjusega, kinnitada ei saa, kuni operaator laiuse sisestab.
        Dim reason As String = Nothing
        For Each state In {"Ok", "Check"}
            Dim noWidth As New DxfSorter.CutPartRow("x.dxf")
            noWidth.Assign(Made(state, fills:=False))
            Require(noWidth.Level = DxfSorter.CutPartLevel.Error AndAlso noWidth.RealWidth = 0 AndAlso Not noWidth.CanExport AndAlso Not noWidth.IsUsable, state & " + FillsRealSize=False: punane, laiust ei ole")
            Require(noWidth.Status.Contains("Sisesta tegelik laius mm."), state & " + FillsRealSize=False: olekus on põhjus, sai " & noWidth.Status)
            Require(Not noWidth.TrySetReviewed(True, reason) AndAlso reason.Contains("tegelik laius"), state & " + FillsRealSize=False: kinnitada ei saa")
            Dim marked = DxfSorter.CutPartRow.MarkUsable({noWidth}, True)
            Require(marked.StartsWith("Märgitud 0/1 rohelist faili.", StringComparison.Ordinal) AndAlso Not noWidth.Reviewed, state & " + FillsRealSize=False: Märgi kõik kasutatavad jätab märkimata, sai " & marked)
            noWidth.SetRealWidthText("100")
            Require(noWidth.Level = DxfSorter.CutPartLevel.Ok AndAlso noWidth.CanExport AndAlso noWidth.TrySetReviewed(True, reason), state & " + FillsRealSize=False: sisestatud laiusega roheline ja kinnitatav")
        Next
        ' Valikust ei teki ühtegi detaili ja valiku viga puudub: punane põhjusega, ka käsitsi sisestatud laiusega.
        Dim noParts As New DxfSorter.CutPartRow("x.dxf")
        noParts.Assign(Made("Ok", parts:=0))
        Require(noParts.Level = DxfSorter.CutPartLevel.Error AndAlso Not noParts.CanExport AndAlso Not noParts.IsUsable AndAlso noParts.Status.Contains("ühtegi detaili"), "PartCount=0 ilma valiku veata: punane põhjusega, sai " & noParts.Level.ToString() & " " & noParts.Status)
        Require(Not noParts.TrySetReviewed(True, reason), "PartCount=0: kinnitada ei saa")
        noParts.SetScaleText("3")
        Require(noParts.Level = DxfSorter.CutPartLevel.Error AndAlso Not noParts.IsUsable, "PartCount=0: käsitsi mõõtkava ei tee rida roheliseks")
        noParts.SetRealWidthText("100")
        Require(noParts.Level = DxfSorter.CutPartLevel.Error AndAlso Not noParts.TrySetReviewed(True, reason), "PartCount=0: käsitsi laius ei tee rida roheliseks")
        ' Vaate valikut ootav rida jääb siniseks ka siis, kui laiust pole: valik tuleb enne.
        Dim open = Made("Ok", fills:=False)
        open.Views = {New DxfSorter.PrepView With {.Index = 0, .ContourId = 0}, New DxfSorter.PrepView With {.Index = 1, .ContourId = 0}}
        Dim blue As New DxfSorter.CutPartRow("x.dxf")
        blue.Assign(open)
        Require(blue.NeedsViewChoice AndAlso blue.Level = DxfSorter.CutPartLevel.Choose AndAlso blue.RealWidth = 0, "avatud vaate valik ilma laiuseta: sinine, sai " & blue.Level.ToString())
    End Sub

    Private Sub ParseNumbers()
        Dim nbsp = ChrW(&HA0), narrow = ChrW(&H202F), thin = ChrW(&H2009)
        ' Tühikurühmitus nagu Calculaatori NumberInput: 1-3 numbrit ja seejärel täpselt kolm numbrit rühma kohta.
        For Each c In {("12,5", 12.5), ("12.5", 12.5), (" 12,5 mm ", 12.5), ("×6", 6.0), ("x0,5", 0.5), ("1 500", 1500.0), ("", 0.0),
                       ("1 500,5", 1500.5), ("12 500", 12500.0), ("123 456 789", 123456789.0), ("1" & nbsp & "500", 1500.0), ("1" & narrow & "500,5", 1500.5), ("1" & thin & "500", 1500.0),
                       (",5", 0.5), ("+12,5", 12.5), ("-0", 0.0), ("1 500 mm", 1500.0)}
            Require(Near(DxfSorter.CutPartRow.ParseNumber(c.Item1, "arv"), c.Item2), "'" & c.Item1 & "'")
        Next
        For Each bad In {"1.000,5", "abc", "-3", "1e3", "12 5", "1 50", "1 2 3", "1 5000", "1234 567", "1 500 5", "12" & nbsp & "5", "1,5 0", "mm", "-", "1,5,5"}
            Try
                DxfSorter.CutPartRow.ParseNumber(bad, "arv")
                Throw New Exception("'" & bad & "' peab andma ArgumentException-i")
            Catch ex As ArgumentException
            End Try
        Next
    End Sub
End Module
