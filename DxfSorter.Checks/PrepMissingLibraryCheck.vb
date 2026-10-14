' Jookseb kontrollprogrammi koopiast, kust DrawingPrep.Core.dll on eemaldatud (PrepLibraryRegression.MissingLibraryCheck).
' Siin ei tohi otse kasutada ühtegi teegi tüüpi: ainult silla DxfSorter.DrawingPrepAnalysis kaudu.
Module PrepMissingLibraryCheck
    Public Sub Run(dxf As String)
        DxfSorter.DrawingPrepAnalysis.LogSink = Sub(category, message) Console.WriteLine(category & ": " & message)
        Dim result = DxfSorter.DrawingPrepAnalysis.Analyze(dxf)
        If result.ScaleState <> "Error" OrElse result.ErrorText Is Nothing OrElse Not result.ErrorText.StartsWith("DrawingPrep teek ei laadinud") Then Throw New Exception("Teegita peab analüüs andma rea vea, sai " & result.ScaleState & " " & result.ErrorText)
        If result.ScaleText <> "analüüs ebaõnnestus" OrElse result.ToReport()("error").ToString() <> result.ErrorText Then Throw New Exception("Teegita rea tekst ja aruanne, sai " & result.ScaleText)
        If DxfSorter.DrawingPrepAnalysis.Analyze("joonis.pdf").ScaleState <> "NotApplicable" Then Throw New Exception("PDF-i rida ei sõltu teegist")
        Console.WriteLine("PASS: DrawingPrep teegita: " & result.ErrorText)
    End Sub
End Module
