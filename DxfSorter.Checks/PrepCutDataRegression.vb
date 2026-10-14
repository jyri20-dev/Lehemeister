Imports System.IO
Imports DxfSorter.Checks.CutPartChecks

' E3a: DrawingPrep tulemuse lõikedetaili andmed (kontuurid, vaated, mõõtkava üksikasjad) ja operaatori vaate valik (DxfSorter.Prep).
Module PrepCutDataRegression
    Public Sub Run(fixtures As String)
        Check("Prep: 1:6 joonise valitud kontuurid, mõõtkava ja detailide arv", Sub() PrepScale6(fixtures))
        Check("Prep: kolm sarnast vaadet ja operaatori vaate valik", Sub() PrepThreeViews(fixtures))
    End Sub

    Private Sub PrepScale6(fixtures As String)
        For Each name In {"scale6.dxf", "scale6.dwg"}
            Dim r = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, name))
            Require(r.ScaleState = "Ok" AndAlso r.HasScaleDecision AndAlso r.FillsRealSize, name & ": Ok ja päris suurus mõõtkavast, sai " & r.ScaleState & " " & r.ErrorText)
            Require(r.SelectedRings.Count = 2, name & ": valitud kontuure 2 (välisäär ja auk), sai " & r.SelectedRings.Count.ToString())
            Require(r.PartCount = 1 AndAlso r.SelectionProblem Is Nothing, name & ": üks detail, sai " & r.PartCount.ToString() & " " & r.SelectionProblem)
            Require(r.FrameRemoved AndAlso r.Views.Count = 0 AndAlso Not r.ViewChoiceOpen, name & ": raam eemaldatud, vaate valikut pole")
            Require(r.Contours.Count >= r.SelectedRings.Count AndAlso r.Contours.All(Function(c) c.Points.Count >= 3), name & ": kontuurid tippudega")
        Next
    End Sub

    Private Sub PrepThreeViews(fixtures As String)
        Dim r = DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "three-views.dwg"))
        Require(r.Views.Count = 3 AndAlso r.ViewChoiceOpen AndAlso Not r.ViewChosenByOperator, "kolm vaadet ja valik avatud, sai " & r.Views.Count.ToString())
        Require(r.Views.Where(Function(v) v.Recommended).Count() = 1 AndAlso r.ActiveView >= 0, "üks soovitus ja aktiivne vaade")
        Require(r.Views.All(Function(v) v.SelectedIds.Count >= 1 AndAlso v.DrawnWidth > 0 AndAlso v.DrawnHeight > 0 AndAlso v.SizeText.Length > 0), "igal vaatel kontuurid, suurus ja tekst")
        Dim other = Enumerable.Range(0, 3).First(Function(i) i <> r.ActiveView)
        Dim chosen = DxfSorter.DrawingPrepAnalysis.ChooseView(r, other)
        Require(chosen.ViewChosenByOperator AndAlso Not chosen.ViewChoiceOpen AndAlso chosen.ActiveView = other, "valik suleb vaate valiku")
        Dim ids = chosen.Contours.Where(Function(c) c.Selected).Select(Function(c) c.Id).OrderBy(Function(i) i).ToList()
        Require(ids.SequenceEqual(r.Views(other).SelectedIds.OrderBy(Function(i) i)), "valitud on valitud vaate kontuurid")
        Require(chosen.MainViewChoice.Contains("Vaade valitud") AndAlso chosen.MainViewWarning.Length = 0, "otsus asendab programmi oletuse: " & chosen.MainViewChoice)
        Require(chosen.SourceLength = r.SourceLength AndAlso chosen.SourceWriteTimeUtc = r.SourceWriteTimeUtc, "algfaili tempel säilib")
        Try
            DxfSorter.DrawingPrepAnalysis.ChooseView(chosen, 7)
            Throw New Exception("olematu vaade peab andma ArgumentOutOfRangeException-i")
        Catch ex As ArgumentOutOfRangeException
        End Try
    End Sub
End Module
