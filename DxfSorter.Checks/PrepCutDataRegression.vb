Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.Checks.CutPartChecks

' E3a: DrawingPrep tulemuse lõikedetaili andmed (kontuurid, vaated, mõõtkava üksikasjad) ja operaatori vaate valik (DxfSorter.Prep).
' See on ainus kontroll, mis võrdleb teegi PreparedDrawing'it ja selle kaardistust DrawingPrepResult'iks päris teegiga (hilisemate ülesannete
' kontrollid kasutavad käsitsi koostatud tulemusi või aknaid). Seepärast kontrollitakse iga kaardistatud välja väärtust fikstuuri teadaoleva
' sisu vastu (mitte ainult olemasolu), ja kontuurid ning vaated seotakse omavahel (tunnus, tipud, pindala, joonistatud suurus).
' Fikstuurid: DrawingPrep.Regression --write-prep-fixtures (scale6, three-views, unitless, assumed, conflict) ja jooksu ajal kirjutatud
' ASCII DXF-id (vaade ilma mõõtudeta, vaated erineva mõõtkavaga, suur leht, mitu detaili, puutuv kontuur, loetamatu fail pärast EOF-i).
' Teadlikult kontrollimata (teegi bb7107b juures ühegi failiga kättesaamatud):
'  - FallbackScale ja FallbackConflict: tekivad ainult siis, kui DxfDimensionScaleService.Collect ei loe faili, aga Analyze loeb; mõlemad
'    parsivad faili samamoodi (Analyze annab 50 MB piiri ja loetamatu faili korral samuti ainult teate), seega jääb vihjeteta joonisel
'    kontrollitavaks FallbackMessage ja see, et Fallback* on otsusega joonisel tühi (PrepNoHints, PrepScale6, PrepScaleStates).
'  - SelectionProblem = "Valitud kontuure ei ole.": DrawingContourSelection.Apply valib alati vähemalt põhivaate ja kontuurid on ≥ 3 tipuga.
Module PrepCutDataRegression
    Public Sub Run(fixtures As String)
        Dim scratch = Path.Combine(Path.GetTempPath(), "DxfSorter-cutpart-prep-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(scratch)
        Try
            Check("Prep: 1:6 joonise valitud kontuurid, mõõtkava ja detailide arv", Sub() PrepScale6(fixtures))
            Check("Prep: kolm sarnast vaadet ja operaatori vaate valik", Sub() PrepThreeViews(fixtures))
            Check("Prep: vaade ilma mõõtudeta ja vaated erineva mõõtkavaga (DXF)", Sub() PrepViewScales(scratch))
            Check("Prep: mõõtkava otsuse olekud ja lehe koefitsient", Sub() PrepScaleStates(fixtures, scratch))
            Check("Prep: vihjeteta joonis (mõõtude lugemine ebaõnnestub)", Sub() PrepNoHints(fixtures, scratch))
            Check("Prep: mitu detaili ja valiku viga", Sub() PrepSelection(scratch))
            Check("Prep: vaate valiku veateed", Sub() PrepChooseViewErrors(fixtures))
        Finally
            Try
                Directory.Delete(scratch, True)
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        End Try
    End Sub

    ' Ootus ühele vaatele: joonistatud suurus, mõõtkava (0 = mõõtmata), mõõtude arv ja tekstid, mida teek selle vaate kohta ütleb.
    Private NotInheritable Class ViewExpectation
        Public Width As Double
        Public Height As Double
        Public Factor As Double
        Public Dimensions As Integer
        Public Holes As Integer
        Public Assumed As Boolean
        Public SizeText As String = ""
        Public Sentence As String = ""
        Public MessageStart As String = ""
        Public MessageEnd As String = ""
    End Class

    ' Vaade, mille mõõdud annavad mõõtkava ×factor (päris suurus = joonistatud × factor).
    Private Function Measured(drawnWidth As Double, drawnHeight As Double, factor As Double, Optional holes As Integer = 1) As ViewExpectation
        Dim size = Fmt(drawnWidth * factor) & " × " & Fmt(drawnHeight * factor)
        Return New ViewExpectation With {
            .Width = drawnWidth, .Height = drawnHeight, .Factor = factor, .Dimensions = 3, .Holes = holes, .Assumed = False, .SizeText = size,
            .Sentence = "päris " & size & " mm, mõõtkava ×" & Fmt(factor),
            .MessageStart = "Mõõtkava ×" & Fmt(factor),
            .MessageEnd = "Joonistatud " & Fmt(drawnWidth) & " × " & Fmt(drawnHeight) & " → päris " & size & " mm."}
    End Function

    ' Vaade, mida ükski mõõt ei mõõda: ×1 on ainult eeldatud faili ühikust (ScaleFactor 0, ScaleAssumed).
    Private Function Unmeasured(drawnWidth As Double, drawnHeight As Double, Optional holes As Integer = 1) As ViewExpectation
        Dim size = Fmt(drawnWidth) & " × " & Fmt(drawnHeight)
        Return New ViewExpectation With {
            .Width = drawnWidth, .Height = drawnHeight, .Factor = 0, .Dimensions = 0, .Holes = holes, .Assumed = True, .SizeText = "eeldatud " & size,
            .Sentence = "eeldatud ×1: " & size & " mm (vaatel pole mõõte, ×1 tuleb faili ühikust)",
            .MessageStart = "MÕÕTKAVA ×1 EELDATUD",
            .MessageEnd = "Kontrolli suurust: " & size & " mm."}
    End Function

    Private Sub PrepScale6(fixtures As String)
        For Each name In {"scale6.dxf", "scale6.dwg"}
            Dim r = Analyze(Path.Combine(fixtures, name))
            Require(r.ScaleState = "Ok" AndAlso r.HasScaleDecision AndAlso r.FillsRealSize, name & ": Ok ja päris suurus mõõtkavast, sai " & r.ScaleState & " " & r.ErrorText)
            Require(r.UnitsKnown, name & ": ühik on millimeeter, UnitsKnown peab olema tõene")
            Require(r.ScaleMessage.StartsWith("Mõõtkava ×6", StringComparison.Ordinal) AndAlso r.ScaleMessage.Contains("päris 100 × 50 mm"), name & ": mõõtkava teade, sai '" & r.ScaleMessage & "'")
            Require(r.ScaleNotes.Count = 0, name & ": leht on A3, märkusi ei tohi olla, sai " & String.Join(" | ", r.ScaleNotes))
            Require(r.FrameRemoved, name & ": leheraam on eemaldatud")
            Require(Not r.FallbackScale.HasValue AndAlso Not r.FallbackConflict AndAlso r.FallbackMessage = "", name & ": mõõtkava otsusega joonisel on Fallback* tühi, sai '" & r.FallbackMessage & "'")

            ' Kontuurid: kirjanurk (175 × 27, valimata), välisäär 100 × 50 mm 1:6 (16,67 × 8,33 joonisühikut) ja auk Ø10 mm.
            Require(r.Contours.Count = 3, name & ": kontuure 3 (kirjanurk, välisäär, auk), sai " & r.Contours.Count)
            ContoursConsistent(name, r)
            Dim titles = r.Contours.Where(Function(c) Near(c.Area, 175.0 * 27.0, 0.000001)).ToList()
            Require(titles.Count = 1 AndAlso Not titles(0).Selected, name & ": kirjanurk (pindala 4725) on ainus valimata kontuur")
            Dim outlines = r.Contours.Where(Function(c) Near(c.Area, 100.0 * 50.0 / 36.0, 0.000001)).ToList()
            Require(outlines.Count = 1 AndAlso outlines(0).Selected, name & ": välisäär (pindala 5000/36) on valitud")
            Dim outer = Extent(outlines(0).Points)
            Require(Near(outer(0), 0, 0.000001) AndAlso Near(outer(1), 0, 0.000001) AndAlso Near(outer(2), 100.0 / 6, 0.000001) AndAlso Near(outer(3), 50.0 / 6, 0.000001),
                    name & ": välisääre tipud peavad ulatuma (0, 0)-(16,67, 8,33), sai " & Fmt(outer(0)) & ", " & Fmt(outer(1)) & " - " & Fmt(outer(2)) & ", " & Fmt(outer(3)))
            Dim holes = r.Contours.Where(Function(c) c.Selected AndAlso c.Id <> outlines(0).Id).ToList()
            Dim circle = Math.PI * (5.0 / 6) * (5.0 / 6)
            Require(holes.Count = 1 AndAlso holes(0).Area < circle AndAlso holes(0).Area > 0.95 * circle, name & ": auk Ø10/6 on valitud, pindala veidi alla ringi " & Fmt(circle) & ", auke " & holes.Count)
            Dim holeBox = Extent(holes(0).Points)
            Require(Near((holeBox(0) + holeBox(2)) / 2, 100.0 / 12, 0.01) AndAlso Near((holeBox(1) + holeBox(3)) / 2, 50.0 / 12, 0.01), name & ": augu keskpunkt on välisääre keskel")
            Require(r.SelectedRings.Count = 2, name & ": valitud kontuure 2 (välisäär ja auk), sai " & r.SelectedRings.Count)
            Require(r.PartCount = 1 AndAlso r.SelectionProblem Is Nothing, name & ": üks detail, sai " & r.PartCount & " " & r.SelectionProblem)

            ' Üks selge põhivaade: vaate valikut ei ole ja programmi otsuse tekste pole.
            Require(r.Views.Count = 0 AndAlso r.ViewCandidates = 0 AndAlso r.ActiveView = -1 AndAlso Not r.ViewChosenByOperator AndAlso Not r.ViewChoiceOpen, name & ": vaate valikut pole")
            Require(r.MainViewWarning = "" AndAlso r.MainViewChoice = "", name & ": vaate hoiatust ega valikut pole")
        Next
    End Sub

    Private Sub PrepThreeViews(fixtures As String)
        Dim r = Analyze(Path.Combine(fixtures, "three-views.dwg"))
        Dim expected = {Measured(150, 40, 1), Measured(150, 45, 1), Measured(150, 50, 1)}
        Require(r.ViewChoiceOpen AndAlso Not r.ViewChosenByOperator, "kolm vaadet: valik peab olema avatud")
        Require(r.ScaleState = "Ok" AndAlso r.HasScaleDecision AndAlso r.FillsRealSize AndAlso r.UnitsKnown AndAlso r.FrameRemoved, "kolme vaatega joonis: Ok, päris suurus, mm, raam eemaldatud, sai " & r.ScaleState & " " & r.ErrorText)
        Require(r.Contours.Count = 7, "kontuure 7 (kirjanurk, kolm välisääre, kolm ava), sai " & r.Contours.Count)
        ContoursConsistent("kolm vaadet", r)
        ViewsMatch("kolm vaadet", r, expected, 2)
        Require(r.ActiveView = 2, "aktiivne vaade on soovitatud (suurim, 3. lugemisjärjekorras), sai " & r.ActiveView)
        SelectionIs("kolm vaadet", r, r.Views(2).SelectedIds)
        Require(r.ScaleMessage = r.Views(2).ScaleMessage AndAlso r.ScaleMessage.EndsWith("Joonistatud 150 × 50 → päris 150 × 50 mm.", StringComparison.Ordinal), "kehtiv mõõtkava on soovitatud vaate oma, sai '" & r.ScaleMessage & "'")
        Require(r.Scale.HasValue AndAlso Near(r.Scale.Value, 1), "mõõtkava ×1")
        Dim guess = r.Views(2)
        Require(r.MainViewWarning.Contains("Joonisel on 3 sarnast vaadet") AndAlso r.MainViewWarning.Contains("soovitus oli #" & (guess.ContourId + 1) & " 150 × 50 (päris 150 × 50 mm)"), "programmi oletus nimetab soovitatud vaate, sai '" & r.MainViewWarning & "'")
        Require(r.MainViewChoice = "", "operaator pole veel valinud, otsuse teksti ei tohi olla, sai '" & r.MainViewChoice & "'")
        ChooseEach("kolm vaadet", r, expected, 2)

        ' Valik tehakse ka juba valitud tulemusel: teine valik asendab esimese (otsuse tekst ja valitud kontuurid).
        Dim first = DxfSorter.DrawingPrepAnalysis.ChooseView(r, 0)
        Dim again = DxfSorter.DrawingPrepAnalysis.ChooseView(first, 2)
        Require(again.ActiveView = 2 AndAlso again.ViewChosenByOperator AndAlso Not again.ViewChoiceOpen, "teine valik asendab esimese, aktiivne " & again.ActiveView)
        Require(again.MainViewChoice.StartsWith("Vaade valitud: vaade 3/3", StringComparison.Ordinal), "teine valik asendab esimese otsuse teksti, sai '" & again.MainViewChoice & "'")
        SelectionIs("teine valik", again, again.Views(2).SelectedIds)
    End Sub

    ' Vaated DXF-ist: mõõtudeta vaade ja erineva mõõtkavaga vaated (mõõdud on käsitsi ülekirjutatud numbritega, nagu Calculaatori V2/V3).
    Private Sub PrepViewScales(scratch As String)
        Dim mixedPath = Path.Combine(scratch, "mixed.dxf")
        WriteStackDxf(mixedPath, 1, {(150.0, 50.0, 1.0, True, 1), (200.0, 60.0, 2.0, True, 2), (150.0, 42.0, 1.0, True, 0)})
        Dim mixed = Analyze(mixedPath)
        Dim mixedExpected = {Measured(150, 42, 1, 0), Measured(100, 30, 2, 2), Measured(150, 50, 1, 1)}
        Require(mixed.ViewChoiceOpen AndAlso Not mixed.ViewChosenByOperator, "erineva mõõtkavaga vaated: valik peab olema avatud")
        ContoursConsistent("erinev mõõtkava", mixed)
        ViewsMatch("erinev mõõtkava", mixed, mixedExpected, 1)
        Require(mixed.ActiveView = 1, "soovitus on suurim päris suuruse järgi (1:2 vaade), sai " & mixed.ActiveView)
        SelectionIs("erinev mõõtkava", mixed, mixed.Views(1).SelectedIds)
        Require(mixed.ScaleState = "Ok" AndAlso mixed.Scale.HasValue AndAlso Near(mixed.Scale.Value, 2) AndAlso mixed.ScaleMessage = mixed.Views(1).ScaleMessage, "kehtiv mõõtkava on soovitatud vaate ×2, sai " & mixed.ScaleState & " '" & mixed.ScaleMessage & "'")
        Require(mixed.MainViewWarning.Contains("soovitus oli #" & (mixed.Views(1).ContourId + 1) & " 100 × 30 (päris 200 × 60 mm), suurim päris suuruse järgi"), "oletus nimetab päris suuruse, sai '" & mixed.MainViewWarning & "'")
        ChooseEach("erinev mõõtkava", mixed, mixedExpected, 1)

        Dim gapPath = Path.Combine(scratch, "gap.dxf")
        WriteStackDxf(gapPath, 1, {(150.0, 50.0, 1.0, True, 1), (150.0, 45.0, 1.0, False, 1), (150.0, 40.0, 1.0, True, 1)})
        Dim gap = Analyze(gapPath)
        Dim gapExpected = {Measured(150, 40, 1), Unmeasured(150, 45), Measured(150, 50, 1)}
        Require(gap.ViewChoiceOpen AndAlso gap.ActiveView = 2, "mõõtudeta vaatega joonis: valik avatud ja soovitus on mõõdetud vaade, aktiivne " & gap.ActiveView)
        ContoursConsistent("mõõtudeta vaade", gap)
        ViewsMatch("mõõtudeta vaade", gap, gapExpected, 2)
        ChooseEach("mõõtudeta vaade", gap, gapExpected, 2)
    End Sub

    Private Sub PrepScaleStates(fixtures As String, scratch As String)
        ' Ühikuta, mõõtudeta joonis: mõõtkava teadmata, päris laiust ei saa mõõtkavast täita, ühik pole teada.
        Dim unitless = Analyze(Path.Combine(fixtures, "unitless.dxf"))
        ContoursConsistent("unitless.dxf", unitless)
        Require(unitless.ScaleState = "Unknown" AndAlso unitless.HasScaleDecision AndAlso Not unitless.FillsRealSize AndAlso Not unitless.UnitsKnown, "unitless.dxf: Unknown, otsus olemas, päris laiust ei täideta, ühik teadmata, sai " & unitless.ScaleState)
        Require(unitless.ScaleMessage.StartsWith("MÕÕTKAVA TEADMATA", StringComparison.Ordinal) AndAlso unitless.ScaleMessage.Contains("Joonistatud suurus 100 × 50"), "unitless.dxf: mõõtkava teade, sai '" & unitless.ScaleMessage & "'")
        Require(unitless.ScaleNotes.Count = 0 AndAlso Not unitless.FrameRemoved AndAlso unitless.Views.Count = 0, "unitless.dxf: märkusi, raami ega vaateid pole")
        Require(unitless.Contours.Count = 2 AndAlso unitless.Contours.All(Function(c) c.Selected) AndAlso unitless.SelectedRings.Count = 2, "unitless.dxf: välisäär ja auk on mõlemad valitud, kontuure " & unitless.Contours.Count)
        Dim unitlessOuter = unitless.Contours.OrderByDescending(Function(c) c.Area).First()
        Dim unitlessBox = Extent(unitlessOuter.Points)
        Require(Near(unitlessOuter.Area, 5000, 0.000001) AndAlso Near(unitlessBox(0), 0, 0.000001) AndAlso Near(unitlessBox(1), 10, 0.000001) AndAlso Near(unitlessBox(2), 100, 0.000001) AndAlso Near(unitlessBox(3), 60, 0.000001), "unitless.dxf: välisäär 100 × 50 punktist (0, 10)")
        Require(unitless.PartCount = 1 AndAlso unitless.SelectionProblem Is Nothing, "unitless.dxf: üks detail")
        Require(Not unitless.FallbackScale.HasValue AndAlso Not unitless.FallbackConflict AndAlso unitless.FallbackMessage = "", "unitless.dxf: Fallback* on otsusega joonisel tühi")

        ' Millimeetrid ilma mõõtudeta: ×1 on eeldatud, päris laiust võib täita.
        Dim assumed = Analyze(Path.Combine(fixtures, "assumed.dxf"))
        ContoursConsistent("assumed.dxf", assumed)
        Require(assumed.ScaleState = "Assumed" AndAlso assumed.HasScaleDecision AndAlso assumed.FillsRealSize AndAlso assumed.UnitsKnown AndAlso assumed.FrameRemoved, "assumed.dxf: Assumed, päris suurus, mm, raam eemaldatud, sai " & assumed.ScaleState)
        Require(assumed.ScaleMessage.StartsWith("MÕÕTKAVA ×1 EELDATUD", StringComparison.Ordinal) AndAlso assumed.ScaleMessage.EndsWith("Kontrolli suurust: 100 × 50 mm.", StringComparison.Ordinal), "assumed.dxf: mõõtkava teade, sai '" & assumed.ScaleMessage & "'")
        Dim assumedUnselected = assumed.Contours.Where(Function(c) Not c.Selected).ToList()
        Require(assumed.Contours.Count = 3 AndAlso assumedUnselected.Count = 1 AndAlso Near(assumedUnselected(0).Area, 175.0 * 27.0, 0.000001), "assumed.dxf: valimata on ainult kirjanurk (175 × 27), kontuure " & assumed.Contours.Count)
        Require(assumed.SelectedRings.Count = 2 AndAlso Near(assumed.Contours.Where(Function(c) c.Selected).Max(Function(c) c.Area), 5000, 0.000001) AndAlso assumed.PartCount = 1, "assumed.dxf: valitud välisäär 100 × 50 ja auk, üks detail")

        ' Kaks mõõtkava samal vaatel: vastuolu, päris laiust ei täideta, põhjus on teates.
        Dim conflict = Analyze(Path.Combine(fixtures, "conflict.dxf"))
        ContoursConsistent("conflict.dxf", conflict)
        Require(conflict.ScaleState = "Conflict" AndAlso conflict.HasScaleDecision AndAlso Not conflict.FillsRealSize AndAlso conflict.UnitsKnown AndAlso conflict.FrameRemoved, "conflict.dxf: Conflict, päris laiust ei täideta, mm, sai " & conflict.ScaleState)
        Require(conflict.ScaleMessage.StartsWith("MÕÕTKAVA VASTUOLU", StringComparison.Ordinal) AndAlso conflict.ScaleMessage.Contains("×1 (2 mõõtu)") AndAlso conflict.ScaleMessage.Contains("×6 (2 mõõtu)"), "conflict.dxf: vastuolu põhjus teates, sai '" & conflict.ScaleMessage & "'")
        Require(Not conflict.Scale.HasValue AndAlso conflict.SelectedRings.Count = 2 AndAlso conflict.PartCount = 1, "conflict.dxf: mõõtkava puudub, valitud välisäär ja auk")

        ' Suurem leht kui A3: märkus (lehe koefitsient on vihje, mõõtkava tuleb mõõtudest).
        Dim sheetPath = Path.Combine(scratch, "sheet2.dxf")
        WriteStackDxf(sheetPath, 2, {(150.0, 50.0, 1.0, True, 1)})
        Dim sheet = Analyze(sheetPath)
        ContoursConsistent("sheet2.dxf", sheet)
        Require(sheet.ScaleState = "Ok" AndAlso sheet.FrameRemoved AndAlso sheet.Views.Count = 0 AndAlso sheet.PartCount = 1, "sheet2.dxf: Ok, raam eemaldatud, üks vaade, sai " & sheet.ScaleState & " " & sheet.ErrorText)
        Require(sheet.ScaleNotes.Count = 1 AndAlso sheet.ScaleNotes(0).StartsWith("Leht on ×2 A3", StringComparison.Ordinal) AndAlso sheet.ScaleNotes(0).Contains("840 × 594"), "sheet2.dxf: märkus lehe koefitsiendi kohta, sai '" & String.Join(" | ", sheet.ScaleNotes) & "'")
        Require(sheet.Contours.Count = 3 AndAlso sheet.SelectedRings.Count = 2 AndAlso Near(sheet.Contours.Where(Function(c) c.Selected).Max(Function(c) c.Area), 7500, 0.000001), "sheet2.dxf: kirjanurk valimata, välisäär 150 × 50 ja auk valitud")
    End Sub

    ' Mõõtude lugemine ebaõnnestub, kuigi joonis loetakse (rida pärast EOF-i ei ole grupikood): vihjeid pole, otsust ei ole, järel on vana analüüsi teade.
    Private Sub PrepNoHints(fixtures As String, scratch As String)
        Dim damaged = Path.Combine(scratch, "lopp.dxf")
        File.Copy(Path.Combine(fixtures, "unitless.dxf"), damaged)
        File.AppendAllText(damaged, vbCrLf & "pole grupikood" & vbCrLf & "x" & vbCrLf)
        Dim r = Analyze(damaged)
        ContoursConsistent("lõpuga fail", r)
        Require(Not r.HasScaleDecision AndAlso Not r.FillsRealSize AndAlso r.ScaleMessage = "" AndAlso r.ScaleNotes.Count = 0, "otsust pole: HasScaleDecision, FillsRealSize, ScaleMessage ja ScaleNotes tühjad, sai '" & r.ScaleMessage & "'")
        Require(r.ScaleState = "Unknown" AndAlso Not r.Scale.HasValue, "otsuseta joonis on tabelis Unknown, sai " & r.ScaleState)
        Require(Not r.FallbackScale.HasValue AndAlso Not r.FallbackConflict, "mõõtudest ei saanud soovitust ega vastuolu")
        Require(r.FallbackMessage = "Mõõtkava analüüs: ASCII DXF pole loetav; kontrolli mõõtu käsitsi.", "vana analüüsi teade, sai '" & r.FallbackMessage & "'")
        Require(Not r.UnitsKnown, "ühik on endiselt teadmata")
        Require(r.Contours.Count = 2 AndAlso r.SelectedRings.Count = 2 AndAlso r.PartCount = 1 AndAlso r.SelectionProblem Is Nothing, "kontuurid loetakse ikka: välisäär ja auk")
    End Sub

    ' Mitu eraldi välisääre = mitu detaili; puutuv kontuur = valiku viga (kontuurid jäävad nähtavale).
    Private Sub PrepSelection(scratch As String)
        Dim twoPath = Path.Combine(scratch, "two-parts.dxf")
        Dim two = DxfHeader(4)
        DxfRect(two, 0, 0, 100, 50)
        DxfRect(two, 200, 0, 60, 40)
        DxfFinish(two, twoPath)
        Dim twoParts = Analyze(twoPath)
        ContoursConsistent("kaks detaili", twoParts)
        Require(twoParts.Contours.Count = 2 AndAlso twoParts.SelectedRings.Count = 2, "kaks välisääre on valitud, sai " & twoParts.SelectedRings.Count)
        Require(twoParts.PartCount = 2 AndAlso twoParts.SelectionProblem Is Nothing, "kaks eraldi välisääre annavad 2 detaili, sai " & twoParts.PartCount & " " & twoParts.SelectionProblem)

        Dim touchPath = Path.Combine(scratch, "touching.dxf")
        Dim touching = DxfHeader(4)
        DxfRect(touching, 0, 0, 100, 50)
        DxfCircle(touching, 50, 10, 10)
        DxfFinish(touching, touchPath)
        Dim problem = Analyze(touchPath)
        ContoursConsistent("puutuv kontuur", problem)
        Require(problem.Contours.Count = 2 AndAlso problem.SelectedRings.Count = 2, "puutuva augu korral on kontuurid ikka valitud, sai " & problem.SelectedRings.Count)
        Require(problem.SelectionProblem IsNot Nothing AndAlso problem.SelectionProblem.StartsWith("Valitud kontuurid lõikuvad või puudutavad üksteist", StringComparison.Ordinal), "valiku viga on teegi teade, sai '" & problem.SelectionProblem & "'")
        Require(problem.PartCount = 0, "veaga valikul detaile ei ole, sai " & problem.PartCount)
    End Sub

    Private Sub PrepChooseViewErrors(fixtures As String)
        RequireThrows(Of InvalidOperationException)(Sub() DxfSorter.DrawingPrepAnalysis.ChooseView(Nothing, 0), "tulemus puudub")
        RequireThrows(Of InvalidOperationException)(Sub() DxfSorter.DrawingPrepAnalysis.ChooseView(New DxfSorter.DrawingPrepResult(), 0), "tulemusel pole teegi joonist (käsitsi koostatud tulemus)")
        Dim onePart = Analyze(Path.Combine(fixtures, "scale6.dxf"))
        RequireThrows(Of ArgumentOutOfRangeException)(Sub() DxfSorter.DrawingPrepAnalysis.ChooseView(onePart, 0), "ühe põhivaatega joonisel pole vaadet 0")
        Dim views = Analyze(Path.Combine(fixtures, "three-views.dwg"))
        RequireThrows(Of ArgumentOutOfRangeException)(Sub() DxfSorter.DrawingPrepAnalysis.ChooseView(views, -1), "vaade -1")
        RequireThrows(Of ArgumentOutOfRangeException)(Sub() DxfSorter.DrawingPrepAnalysis.ChooseView(views, 3), "vaade 3 (vaateid on 3)")
        Dim chosen = DxfSorter.DrawingPrepAnalysis.ChooseView(views, 1)
        RequireThrows(Of ArgumentOutOfRangeException)(Sub() DxfSorter.DrawingPrepAnalysis.ChooseView(chosen, 7), "vaade 7 juba valitud tulemusel")
        ' Keeldumine ei riku tulemust: õige indeks töötab pärast seda.
        Dim after = DxfSorter.DrawingPrepAnalysis.ChooseView(views, 0)
        Require(after.ActiveView = 0 AndAlso after.ViewChosenByOperator, "õige valik töötab pärast keeldumist")
    End Sub

    ' ── Ühised kontrollid ────────────────────────────────────────────────────

    Private Function Analyze(drawingPath As String) As DxfSorter.DrawingPrepResult
        Dim r = DxfSorter.DrawingPrepAnalysis.Analyze(drawingPath)
        Require(r.ScaleState <> "Error", Path.GetFileName(drawingPath) & ": analüüs ebaõnnestus: " & r.ErrorText)
        Return r
    End Function

    ' Kontuuride omavaheline kooskõla: tipud, pindala (tippudest arvutatud), tunnused ja SelectedRings (valitud kontuuride tipud samas järjekorras).
    Private Sub ContoursConsistent(name As String, r As DxfSorter.DrawingPrepResult)
        Require(r.Contours.All(Function(c) c.Points.Count >= 3), name & ": igal kontuuril on vähemalt 3 tippu")
        Require(r.Contours.Select(Function(c) c.Id).Distinct().Count() = r.Contours.Count, name & ": kontuuride tunnused on erinevad")
        For Each contour In r.Contours
            Require(Near(RingArea(contour.Points), contour.Area, 0.000001), name & ": kontuuri " & contour.Id & " pindala " & Fmt(contour.Area) & " ei vasta tippudele (" & Fmt(RingArea(contour.Points)) & ")")
        Next
        Dim selected = r.Contours.Where(Function(c) c.Selected).ToList()
        Require(selected.Count > 0 AndAlso r.SelectedRings.Count = selected.Count, name & ": SelectedRings peab olema valitud kontuurid, sai " & r.SelectedRings.Count & " / " & selected.Count)
        Dim rings = r.SelectedRings
        For i = 0 To selected.Count - 1
            Require(Object.ReferenceEquals(rings(i), selected(i).Points), name & ": SelectedRings(" & i & ") peab olema valitud kontuuri tipud samas järjekorras")
        Next
    End Sub

    ' Kõik vaated: järjekorranumber, joonistatud suurus, mõõtkava, mõõtude arv, tekstid ja seos kontuuridega (tunnus, tipud, augud).
    Private Sub ViewsMatch(name As String, r As DxfSorter.DrawingPrepResult, expected As ViewExpectation(), recommended As Integer)
        Require(r.Views.Count = expected.Length AndAlso r.ViewCandidates = expected.Length, name & ": vaateid " & expected.Length & ", sai " & r.Views.Count)
        Require(r.Views.Where(Function(v) v.Recommended).Count() = 1 AndAlso r.Views(recommended).Recommended, name & ": soovitatud on ainult vaade " & recommended & ", sai " & String.Join(",", r.Views.Select(Function(v) v.Recommended)))
        For i = 0 To expected.Length - 1
            Dim view = r.Views(i)
            Dim want = expected(i)
            Dim label = name & ": vaade " & i & ": "
            Require(view.Index = i, label & "Index " & view.Index)
            Require(Near(view.DrawnWidth, want.Width, 0.000001) AndAlso Near(view.DrawnHeight, want.Height, 0.000001), label & "joonistatud suurus peab olema " & Fmt(want.Width) & " × " & Fmt(want.Height) & ", sai " & Fmt(view.DrawnWidth) & " × " & Fmt(view.DrawnHeight))
            Require(Near(view.ScaleFactor, want.Factor, 0.000001) AndAlso view.ScaleAssumed = want.Assumed, label & "mõõtkava ×" & Fmt(want.Factor) & " (eeldatud " & want.Assumed & "), sai ×" & Fmt(view.ScaleFactor) & " (eeldatud " & view.ScaleAssumed & ")")
            Require(view.Dimensions = want.Dimensions AndAlso view.Holes = want.Holes, label & "mõõte " & want.Dimensions & " ja auke " & want.Holes & ", sai " & view.Dimensions & " ja " & view.Holes)
            Require(view.SizeText = want.SizeText, label & "SizeText '" & want.SizeText & "', sai '" & view.SizeText & "'")
            Require(view.SizeSentence = want.Sentence, label & "SizeSentence '" & want.Sentence & "', sai '" & view.SizeSentence & "'")
            Require(view.ScaleMessage.StartsWith(want.MessageStart, StringComparison.Ordinal) AndAlso view.ScaleMessage.EndsWith(want.MessageEnd, StringComparison.Ordinal), label & "ScaleMessage '" & want.MessageStart & " … " & want.MessageEnd & "', sai '" & view.ScaleMessage & "'")
            Require(view.Recommended = (i = recommended), label & "Recommended peab olema " & (i = recommended))
            Dim outline = r.Contours.SingleOrDefault(Function(c) c.Id = view.ContourId)
            Require(outline IsNot Nothing, label & "välisääre kontuuri " & view.ContourId & " pole")
            Dim outlineBox = Extent(outline.Points)
            Require(Near(outlineBox(2) - outlineBox(0), view.DrawnWidth, 0.000001) AndAlso Near(outlineBox(3) - outlineBox(1), view.DrawnHeight, 0.000001), label & "joonistatud suurus peab olema välisääre tippude ulatus")
            Require(view.SelectedIds.Contains(view.ContourId) AndAlso view.SelectedIds.Count = view.Holes + 1 AndAlso view.SelectedIds.All(Function(id) r.Contours.Any(Function(c) c.Id = id)), label & "SelectedIds on välisäär ja augud kontuuride hulgast")
        Next
    End Sub

    ' Praegu valitud kontuurid on täpselt need tunnused.
    Private Sub SelectionIs(name As String, r As DxfSorter.DrawingPrepResult, ids As IEnumerable(Of Integer))
        Dim selected = r.Contours.Where(Function(c) c.Selected).Select(Function(c) c.Id).OrderBy(Function(i) i).ToList()
        Require(selected.SequenceEqual(ids.OrderBy(Function(i) i)), name & ": valitud kontuurid " & String.Join(",", selected) & " peavad olema vaate kontuurid " & String.Join(",", ids.OrderBy(Function(i) i)))
    End Sub

    ' Iga vaate valik algsel tulemusel: valik suleb vaate valiku, valitud on vaate kontuurid, mõõtkava ja otsuse tekst on selle vaate omad, vaated jäävad samaks.
    Private Sub ChooseEach(name As String, r As DxfSorter.DrawingPrepResult, expected As ViewExpectation(), recommended As Integer)
        For i = 0 To expected.Length - 1
            Dim chosen = DxfSorter.DrawingPrepAnalysis.ChooseView(r, i)
            Dim view = r.Views(i)
            Dim want = expected(i)
            Dim who = name & ", valik " & i
            Require(chosen.ViewChosenByOperator AndAlso Not chosen.ViewChoiceOpen AndAlso chosen.ActiveView = i, who & ": valik suleb vaate valiku ja aktiivne on valitud vaade, sai " & chosen.ActiveView)
            ContoursConsistent(who, chosen)
            SelectionIs(who, chosen, view.SelectedIds)
            Require(chosen.SelectedRings.Count = view.SelectedIds.Count, who & ": SelectedRings on valitud vaate välisäär ja augud")
            ViewsMatch(who & ", vaated", chosen, expected, recommended)
            Require(chosen.MainViewWarning = "", who & ": programmi oletus on asendatud, sai '" & chosen.MainViewWarning & "'")
            Require(chosen.MainViewChoice.StartsWith("Vaade valitud: vaade " & (i + 1) & "/" & expected.Length & " (kontuur #" & (view.ContourId + 1) & ")", StringComparison.Ordinal), who & ": otsuse tekst nimetab vaate ja kontuuri, sai '" & chosen.MainViewChoice & "'")
            If want.Assumed Then
                Require(chosen.MainViewChoice.Contains("mõõtkava ×1 on eeldatud"), who & ": otsuse tekst ütleb, et mõõtkava on eeldatud, sai '" & chosen.MainViewChoice & "'")
            Else
                Require(chosen.MainViewChoice.Contains("päris suurus " & want.SizeText & " mm"), who & ": otsuse tekst nimetab päris suuruse, sai '" & chosen.MainViewChoice & "'")
            End If
            Require(chosen.ScaleMessage = view.ScaleMessage, who & ": kehtiv mõõtkava on selle vaate oma, sai '" & chosen.ScaleMessage & "'")
            Require(chosen.ScaleState = If(want.Assumed, "Assumed", "Ok") AndAlso chosen.HasScaleDecision AndAlso chosen.FillsRealSize, who & ": mõõtkava olek, sai " & chosen.ScaleState)
            Dim expectedScale = If(want.Assumed, 1.0, want.Factor)
            Require(chosen.Scale.HasValue AndAlso Near(chosen.Scale.Value, expectedScale, 0.000001), who & ": mõõtkava ×" & Fmt(expectedScale) & ", sai " & chosen.Scale.ToString())
            Require(chosen.PartCount = 1 AndAlso chosen.SelectionProblem Is Nothing, who & ": üks detail")
            Require(chosen.SourcePath = r.SourcePath AndAlso chosen.SourceLength = r.SourceLength AndAlso chosen.SourceWriteTimeUtc = r.SourceWriteTimeUtc AndAlso chosen.IsCurrent(), who & ": algfaili tempel säilib")
        Next
    End Sub

    Private Sub RequireThrows(Of T As Exception)(action As Action, message As String)
        Try
            action()
        Catch ex As Exception
            If TypeOf ex Is T Then Return
            Throw New Exception(message & ": oodati " & GetType(T).Name & ", tuli " & ex.GetType().Name & " (" & ex.Message & ")")
        End Try
        Throw New Exception(message & ": oodati " & GetType(T).Name & ", erindit ei tulnud")
    End Sub

    Private Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.InvariantCulture)
    End Function

    ' Tippude ulatus: minX, minY, maxX, maxY.
    Private Function Extent(points As IReadOnlyList(Of netDxf.Vector2)) As Double()
        Return {points.Min(Function(p) p.X), points.Min(Function(p) p.Y), points.Max(Function(p) p.X), points.Max(Function(p) p.Y)}
    End Function

    ' Rõnga pindala tippudest (korduv lõpptipp ei muuda midagi).
    Private Function RingArea(points As IReadOnlyList(Of netDxf.Vector2)) As Double
        Dim sum = 0.0
        For i = 0 To points.Count - 1
            Dim a = points(i)
            Dim b = points((i + 1) Mod points.Count)
            sum += a.X * b.Y - b.X * a.Y
        Next
        Return Math.Abs(sum) / 2
    End Function

    ' ── Jooksu ajal kirjutatud ASCII DXF (ühik mm; ilma $ACADVER-ita, seega loeb selle korrastaja sisseehitatud lugeja) ──

    Private Sub DxfPair(text As StringBuilder, code As Integer, value As Object)
        text.Append(code.ToString(CultureInfo.InvariantCulture)).Append(vbLf).Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append(vbLf)
    End Sub

    Private Function DxfHeader(insUnits As Integer) As StringBuilder
        Dim text As New StringBuilder()
        DxfPair(text, 0, "SECTION") : DxfPair(text, 2, "HEADER")
        DxfPair(text, 9, "$INSUNITS") : DxfPair(text, 70, insUnits)
        DxfPair(text, 9, "$MEASUREMENT") : DxfPair(text, 70, 1)
        DxfPair(text, 0, "ENDSEC")
        DxfPair(text, 0, "SECTION") : DxfPair(text, 2, "ENTITIES")
        Return text
    End Function

    Private Sub DxfFinish(text As StringBuilder, path As String)
        DxfPair(text, 0, "ENDSEC") : DxfPair(text, 0, "EOF")
        File.WriteAllText(path, text.ToString())
    End Sub

    Private Sub DxfRect(text As StringBuilder, x As Double, y As Double, width As Double, height As Double)
        DxfPair(text, 0, "LWPOLYLINE") : DxfPair(text, 8, "0") : DxfPair(text, 90, 4) : DxfPair(text, 70, 1)
        For Each corner In {(x, y), (x + width, y), (x + width, y + height), (x, y + height)}
            DxfPair(text, 10, corner.Item1) : DxfPair(text, 20, corner.Item2)
        Next
    End Sub

    Private Sub DxfCircle(text As StringBuilder, centerX As Double, centerY As Double, radius As Double)
        DxfPair(text, 0, "CIRCLE") : DxfPair(text, 8, "0") : DxfPair(text, 10, centerX) : DxfPair(text, 20, centerY) : DxfPair(text, 30, 0) : DxfPair(text, 40, radius)
    End Sub

    Private Sub DxfNote(text As StringBuilder, value As String, x As Double, y As Double, height As Double)
        DxfPair(text, 0, "TEXT") : DxfPair(text, 8, "0") : DxfPair(text, 10, x) : DxfPair(text, 20, y) : DxfPair(text, 30, 0) : DxfPair(text, 40, height) : DxfPair(text, 1, value)
    End Sub

    ' Lineaarne mõõt käsitsi ülekirjutatud numbriga (teek loeb selle päris suuruse väiteks: päris ÷ mõõdetud = vaate mõõtkava).
    Private Sub DxfDimension(text As StringBuilder, index As Integer, x1 As Double, y1 As Double, x2 As Double, y2 As Double, vertical As Boolean, definitionX As Double, definitionY As Double, label As String)
        DxfPair(text, 0, "DIMENSION") : DxfPair(text, 8, "0") : DxfPair(text, 2, "*D" & index.ToString(CultureInfo.InvariantCulture)) : DxfPair(text, 3, "Standard")
        DxfPair(text, 10, definitionX) : DxfPair(text, 20, definitionY) : DxfPair(text, 30, 0) : DxfPair(text, 11, definitionX) : DxfPair(text, 21, definitionY) : DxfPair(text, 31, 0)
        DxfPair(text, 70, 0) : DxfPair(text, 1, label)
        DxfPair(text, 13, x1) : DxfPair(text, 23, y1) : DxfPair(text, 33, 0) : DxfPair(text, 14, x2) : DxfPair(text, 24, y2) : DxfPair(text, 34, 0)
        DxfPair(text, 50, If(vertical, 90, 0))
    End Sub

    ' Paberiraam (A3 × k, külgede suhe √2) ja kirjanurk (175 × 27 × k, viis teksti sees), nagu DrawingPrep.Regression fikstuurides.
    Private Sub DxfSheet(text As StringBuilder, k As Double)
        Dim x = -40 * k, y = -40 * k, w = 420 * k, h = 297 * k
        DxfRect(text, x, y, w, h)
        Dim blockX = x + w - 185 * k, blockY = y + 10 * k, blockHeight = 27 * k
        DxfRect(text, blockX, blockY, 175 * k, blockHeight)
        For i = 0 To 4
            DxfNote(text, "Kirjanurk " & i.ToString(CultureInfo.InvariantCulture), blockX + (5 + i * 3) * k, blockY + ((4 + i * 4) * k) Mod (blockHeight - 2 * k), 2.5 * k)
        Next
    End Sub

    ' Vaated üksteise kohal (esimene on madalaim), igaüks ristkülik, 0-2 ava ja soovi korral kolm mõõtu mõõtkavas 1:Scale; leht ja kirjanurk sheetFactor-iga.
    Private Sub WriteStackDxf(path As String, sheetFactor As Double, views As (Width As Double, Height As Double, Scale As Double, Dimensioned As Boolean, Holes As Integer)())
        Dim text = DxfHeader(4)
        Dim y = 10.0
        Dim index = 1
        For Each view In views
            Dim w = view.Width / view.Scale, h = view.Height / view.Scale
            DxfRect(text, 0, y, w, h)
            Dim radius = Math.Min(view.Width, view.Height) / 10 / view.Scale
            If view.Holes = 1 Then DxfCircle(text, w / 2, y + h / 2, radius)
            If view.Holes = 2 Then
                DxfCircle(text, w / 4, y + h / 2, radius)
                DxfCircle(text, w * 3 / 4, y + h / 2, radius)
            End If
            If view.Dimensioned Then
                DxfDimension(text, index, 0, y, w, y, False, w, y - 6, view.Width.ToString(CultureInfo.InvariantCulture)) : index += 1
                DxfDimension(text, index, w, y, w, y + h, True, w + 6, y + h, view.Height.ToString(CultureInfo.InvariantCulture)) : index += 1
                DxfDimension(text, index, 0, y + h / 2, w / 2, y + h / 2, False, w / 2, y + h / 2 + 8 / view.Scale + 2, (view.Width / 2).ToString(CultureInfo.InvariantCulture)) : index += 1
            End If
            y += h + 50
        Next
        DxfSheet(text, sheetFactor)
        DxfFinish(text, path)
    End Sub
End Module
