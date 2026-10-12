Imports System.IO
Imports System.Text.Json

' DrawingPrep (Calculaatori 2.7.27 puhastaja teek) korrastaja sillast: mõõtkava, leht, vaated, hoiatus ja aruande plokk.
' Testjoonised kirjutab DrawingPrep.Regression --write-prep-fixtures (sünteetilised, ACadSharp).
Module PrepLibraryRegression
    Public Sub Run(fixtures As String)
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
        Dim report = JsonSerializer.Serialize(DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "scale6.dxf")).ToReport())
        For Each key In {"""library"":""DrawingPrep""", """library_source_commit"":""bb7107b""", """scale_state"":""Ok""", """scale"":6", """sheet_frame"":true", """view_candidates"":"}
            Require(report.Contains(key), "aruande plokis puudub " & key & ": " & report)
        Next
        Dim logged As New List(Of String)
        DxfSorter.DrawingPrepAnalysis.LogSink = Sub(category, message)
                                                    SyncLock logged
                                                        logged.Add(category & ": " & message)
                                                    End SyncLock
                                                End Sub
        Try
            DxfSorter.DrawingPrepAnalysis.Analyze(Path.Combine(fixtures, "scale6.dwg"))
        Finally
            DxfSorter.DrawingPrepAnalysis.LogSink = Nothing
        End Try
        Console.WriteLine("PASS: DrawingPrep korrastaja sillas: ×6 DWG/DXF, raam, kirjanurk, 3 vaadet, teadmata mõõtkava, PDF '—', viga, aruande plokk (" & logged.Count.ToString() & " logirida).")
    End Sub

    Private Sub Require(condition As Boolean, message As String)
        If Not condition Then Throw New Exception(message)
    End Sub
End Module
