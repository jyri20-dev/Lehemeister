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
            If DxfSorter.Drawing.HasDetailLabels(source) Then Throw New Exception("Üldmärkuseta nimega geomeetriat ei tohi detailide eraldajasse suunata.")
            Console.WriteLine("PASS: CAD-töövoo suunamine mitmekeelsete infosiltide ja lihtsa kontuuri järgi.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub
End Module
