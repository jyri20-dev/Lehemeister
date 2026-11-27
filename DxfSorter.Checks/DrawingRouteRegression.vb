Imports System.IO

Friend Module DrawingRouteRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "DrawingRoute-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim source = Path.Combine(folder, "drawing.dxf")
            For Each value In {"PART_NAME=Bracket", "Positsioon 2", "Поз. 2", "POSITION 7", "POZYCJA 12"}
                Dim drawing As New netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2010)
                drawing.Entities.Add(New netDxf.Entities.Circle(netDxf.Vector3.Zero, 5))
                drawing.Entities.Add(New netDxf.Entities.MText(value, New netDxf.Vector3(10, 20, 0), 3))
                drawing.Save(source)
                If Not DxfSorter.Drawing.HasDetailLabels(source) Then Throw New Exception("Tuntud infosilt peab suunama eraldajasse: " & value)
            Next
            Dim plain As New netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2010)
            plain.Entities.Add(New netDxf.Entities.Circle(netDxf.Vector3.Zero, 5))
            plain.Entities.Add(New netDxf.Entities.Text("Kogus=2; joonise üldmärkus", New netDxf.Vector3(10, 20, 0), 3))
            plain.Save(source)
            If DxfSorter.Drawing.HasDetailLabels(source) Then Throw New Exception("Üldmärkus ei ole detaili silt.")
            ' 1.6.0: sildita joonis läheb samuti eraldajasse (sildita režiim), mitte enam puhastajasse: ring on kinnitust ootav detail.
            Dim unlabelled As New DxfSorter.Drawing(source)
            If unlabelled.Mode <> DxfSorter.DrawingMode.Unlabelled OrElse unlabelled.Parts.Count <> 1 OrElse unlabelled.Parts(0).IsReady OrElse unlabelled.Parts(0).Status <> DxfSorter.Part.ConfirmStatus Then Throw New Exception("Sildita joonis peab andma kinnitust ootava detaili.")
            Console.WriteLine("PASS: CAD-töövoo suunamine mitmekeelsete infosiltide ja lihtsa kontuuri järgi; sildita joonis sildita režiimi.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub
End Module
