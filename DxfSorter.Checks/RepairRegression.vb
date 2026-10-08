Imports System.IO
Imports DxfSorter

Module RepairRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "ContourRepair-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim input = Path.Combine(folder, "source.dxf")
            File.WriteAllText(input, Fixture())
            Dim original = File.ReadAllBytes(input)
            Dim plan = ContourRepair.Analyze(input, New RepairOptions())
            If plan.OriginalEntityCount <> 5 OrElse plan.OpenEndpointsBefore <> 2 OrElse plan.Bridges.Count <> 1 OrElse plan.OpenEndpointsAfter <> 0 Then Throw New Exception("Parandaja peab sulgema ühe väikese vahe ja säilitama augu")
            Dim output = Path.Combine(folder, "repaired.dxf")
            plan.Export(output)
            If Not File.Exists(Path.ChangeExtension(output, ".parandus.json")) OrElse Not original.SequenceEqual(File.ReadAllBytes(input)) Then Throw New Exception("Parandaja peab säilitama algfaili ja looma aruande")
            Try
                plan.Export(output)
                Throw New Exception("Parandaja ei tohi olemasolevat faili üle kirjutada")
            Catch ex As IOException
            End Try
            plan = ContourRepair.Analyze(input, New RepairOptions With {.MaximumGap = 0.001})
            If plan.Bridges.Count <> 0 OrElse plan.OpenEndpointsAfter <> 2 Then Throw New Exception("Liiga suurt vahet ei tohi parandada")
            File.WriteAllText(input, Fixture(Line("F", -1, 0.0025, 1, 0.0025)))
            plan = ContourRepair.Analyze(input, New RepairOptions())
            If plan.Bridges.Count <> 0 Then Throw New Exception("Ühendus ei tohi lõikuda olemasoleva kontuuriga")
            File.WriteAllText(input, Fixture(Line("F", 0.002, 0.002, 0.002, -10)))
            plan = ContourRepair.Analyze(input, New RepairOptions())
            If plan.Bridges.Count <> 0 Then Throw New Exception("Mitme lähima otsa puhul ei tohi sobivat ära arvata")
            File.WriteAllText(input, Fixture().Replace(Pairs("0", "LINE", "5", "D", "8", "CUT"), Pairs("0", "LINE", "5", "D", "8", "OTHER")))
            plan = ContourRepair.Analyze(input, New RepairOptions())
            If plan.Bridges.Count <> 0 Then Throw New Exception("Eri kihtide otsi ei tohi kokku ühendada")
            File.WriteAllText(input, Fixture(Line("F", 10, 0, 20, 0)))
            plan = ContourRepair.Analyze(input, New RepairOptions())
            If plan.BranchEndpoints = 0 OrElse plan.OpenEndpointsAfter = 0 Then Throw New Exception("Harunev ja alles jääv lahtine kontuur peab aruandes nähtav olema")
            File.WriteAllText(input, Fixture(Pairs("0", "SPLINE", "5", "F", "8", "CUT", "10", "1", "20", "1")))
            plan = ContourRepair.Analyze(input, New RepairOptions())
            If plan.UnsupportedEntities <> 1 OrElse plan.Bridges.Count <> 0 Then Throw New Exception("Toetamata kontuur peab automaatse paranduse takistama")
            Dim modern As New netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
            modern.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector3(0, 0, 0), New netDxf.Vector3(10, 0, 0)))
            modern.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector3(10, 0, 0), New netDxf.Vector3(10, 10, 0)))
            modern.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector3(10, 10, 0), New netDxf.Vector3(0, 10, 0)))
            modern.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector3(0, 10, 0), New netDxf.Vector3(0, 0.005, 0)))
            Dim modernInput = Path.Combine(folder, "modern.dxf")
            modern.Save(modernInput)
            plan = ContourRepair.Analyze(modernInput, New RepairOptions())
            Dim modernOutput = Path.Combine(folder, "modern-repaired.dxf")
            plan.Export(modernOutput)
            Dim reopened = netDxf.DxfDocument.Load(modernOutput)
            If reopened Is Nothing OrElse reopened.Entities.All.Count() <> 5 Then Throw New Exception("Uuem DXF peab koos ühenduse tunnuse/omaniku/subklassiga uuesti avanema")
            Console.WriteLine("PASS: parandaja väikesed vahed, augud, algfail, ülekirjutamine, kaugus, ristumised, mitmetimõistetavad otsad, kihid, harunemine ja toetamata objektid.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub
    Private Function Pairs(ParamArray values As String()) As String
        Return String.Join(vbLf, values) & vbLf
    End Function
    Private Function Line(handle As String, x As Double, y As Double, ex As Double, ey As Double) As String
        Return Pairs("0", "LINE", "5", handle, "8", "CUT", "10", x.ToString("R", Globalization.CultureInfo.InvariantCulture), "20", y.ToString("R", Globalization.CultureInfo.InvariantCulture), "11", ex.ToString("R", Globalization.CultureInfo.InvariantCulture), "21", ey.ToString("R", Globalization.CultureInfo.InvariantCulture))
    End Function
    Private Function Fixture(Optional extra As String = "") As String
        Return Pairs("0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1009", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES") &
            Line("A", 0, 0, 10, 0) & Line("B", 10, 0, 10, 10) & Line("C", 10, 10, 0, 10) & Line("D", 0, 10, 0, 0.005) &
            Pairs("0", "CIRCLE", "5", "E", "8", "CUT", "10", "5", "20", "5", "40", "1") & extra & Pairs("0", "ENDSEC", "0", "EOF")
    End Function
End Module
