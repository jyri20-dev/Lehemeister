Imports System.IO
Module Program
    Sub Main(args As String())
        Regression.Run()
        If args.Length <> 2 Then Throw New ArgumentException("Kasutus: DxfSorter.Checks sisend.dxf väljundkaust")
        Dim drawing As New DxfSorter.Drawing(args(0))
        For Each p In drawing.Parts
            Console.WriteLine($"{p.Name};{p.Quantity};{p.Thickness};{p.EntityCount};{p.Status}")
        Next
        For Each warning In drawing.Warnings : Console.WriteLine(warning) : Next
        If drawing.Parts.Any(Function(p) p.Status <> "Valmis") Then Throw New Exception("Kõik näidise detailid peavad olema tuvastatud.")
        Dim files = drawing.Export(args(1), "EM2746_")
        If files.Count <> drawing.Parts.Count Then Throw New Exception("Failide arv ei ühti detailide arvuga.")
        Try
            drawing.Export(args(1), "EM2746_")
            Throw New Exception("Ülekirjutamise kaitse puudub.")
        Catch ex As IOException
            Console.WriteLine("Ülekirjutamise kaitse: OK")
        End Try
        If DxfSorter.Drawing.PlainText("PART_NAME={\fArial|b0;5131+}B") <> "PART_NAME=5131+B" Then Throw New Exception("MTEXT puhastus ebaõnnestus")
        Console.WriteLine($"PASS: {files.Count} detaili eksporditud.")
    End Sub
End Module
