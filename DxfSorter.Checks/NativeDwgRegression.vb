Imports System.IO
Imports System.Text

Friend Module NativeDwgRegression
    Public Sub Run()
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim folder = Path.Combine(Path.GetTempPath(), "NativeDwg-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            For Each version In {netDxf.Header.DxfVersion.AutoCad2000, netDxf.Header.DxfVersion.AutoCad2013}
                Dim stem = version.ToString(), drawingPath = Path.Combine(folder, stem & ".dxf"), dwg = Path.Combine(folder, stem & ".dwg"), output = Path.Combine(folder, stem & "-out.dxf")
                Dim document As New netDxf.DxfDocument(version)
                document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
                Dim unicode = version = netDxf.Header.DxfVersion.AutoCad2013
                Dim layerName = If(unicode, "LÕIGE", "CUT"), blockName = If(unicode, "Detail-ÄÕ", "Detail"), attributeValue = If(unicode, "Поз.2", "Plate-2")
                Dim cut As New netDxf.Tables.Layer(layerName)
                document.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector3(1, 2, 0), New netDxf.Vector3(31, 12, 0)) With {.Layer = cut})
                document.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector3(20, 30, 0), 5) With {.Layer = cut})
                document.Entities.Add(New netDxf.Entities.Arc(New netDxf.Vector3(40, 50, 0), 10, 10, 130) With {.Layer = cut})
                document.Entities.Add(New netDxf.Entities.MText("PART_NAME=" & attributeValue & "\PQUANTITY=4\PTHICKNESS=10", New netDxf.Vector3(60, 70, 0), 3))
                Dim block As New netDxf.Blocks.Block(blockName)
                block.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector3(0, 0, 0), 7) With {.Layer = cut})
                block.AttributeDefinitions.Add(New netDxf.Entities.AttributeDefinition("PART_NAME") With {.Value = attributeValue, .Height = 3})
                Dim insert As New netDxf.Entities.Insert(block, New netDxf.Vector3(100, 200, 0)) With {.Rotation = 30, .Scale = New netDxf.Vector3(-1, 1, 1)}
                document.Entities.Add(insert)
                document.Save(drawingPath)
                Dim imported = ACadSharp.IO.DxfReader.Read(drawingPath)
                For Each record In imported.BlockRecords
                    For Each terminal In record.Entities.OfType(Of ACadSharp.Entities.Seqend)().ToList()
                        record.Entities.Remove(terminal)
                    Next
                Next
                ACadSharp.IO.DwgWriter.Write(dwg, imported)
                Dim bytes = File.ReadAllBytes(dwg)
                If Encoding.ASCII.GetString(bytes.Take(6).ToArray()) <> imported.Header.Version.ToString() Then Throw New Exception("Test peab kasutama päris binaarset DWG-d.")
                Dim reason As String = Nothing
                If Not DxfSorter.NativeDwgConversion.TryConvert(dwg, output, reason, Sub(message) Console.WriteLine("DWG " & message)) Then Throw New Exception("Päris DWG teisendus ebaõnnestus: " & reason)
                If Not bytes.SequenceEqual(File.ReadAllBytes(dwg)) Then Throw New Exception("DWG algfail muutus.")
                Dim actual = netDxf.DxfDocument.Load(output)
                If actual.Entities.All.Count() <> 5 OrElse actual.Entities.Lines.Single().StartPoint.X <> 1 OrElse actual.Entities.Circles.Single().Radius <> 5 OrElse Math.Abs(actual.Entities.Arcs.Single().EndAngle - 130) > 0.000001 Then Throw New Exception("DWG lõikeobjektid ja täpne geomeetria peavad säilima.")
                If actual.DrawingVariables.InsUnits <> netDxf.Units.DrawingUnits.Millimeters OrElse actual.Entities.Circles.Single().Layer.Name <> layerName OrElse actual.Entities.MTexts.Single().Value <> document.Entities.MTexts.Single().Value Then Throw New Exception("DWG ühikud, Unicode-kihid ja infotekstid peavad säilima.")
                Dim actualInsert = actual.Entities.Inserts.Single()
                If actualInsert.Block.Name <> block.Name OrElse actualInsert.Block.Entities.Count <> 1 OrElse actualInsert.Attributes.Single().Value <> attributeValue OrElse actualInsert.Position.X <> 100 OrElse actualInsert.Position.Y <> 200 OrElse actualInsert.Scale.X <> -1 OrElse Math.Abs(actualInsert.Rotation - 30) > 0.000001 Then Throw New Exception("DWG plokk, atribuut, peegeldus ja paigutus peavad säilima.")
                Dim before = File.ReadAllBytes(output)
                Try
                    DxfSorter.NativeDwgConversion.TryConvert(dwg, output, reason)
                    Throw New Exception("Olemasolev DWG väljund peab olema kaitstud.")
                Catch ex As IOException
                End Try
                If Not before.SequenceEqual(File.ReadAllBytes(output)) Then Throw New Exception("Olemasolev väljund muutus.")
                If unicode Then
                    imported.Entities.Add(New ACadSharp.Entities.Face3D With {.FirstCorner = New CSMath.XYZ(0, 0, 0), .SecondCorner = New CSMath.XYZ(10, 0, 0), .ThirdCorner = New CSMath.XYZ(10, 10, 5), .FourthCorner = New CSMath.XYZ(0, 10, 5)})
                    Dim solid = Path.Combine(folder, "unsupported-3d.dwg"), solidOutput = Path.Combine(folder, "unsupported-3d.dxf")
                    ACadSharp.IO.DwgWriter.Write(solid, imported)
                    Dim solidBefore = File.ReadAllBytes(solid)
                    If DxfSorter.NativeDwgConversion.TryConvert(solid, solidOutput, reason) OrElse File.Exists(solidOutput) OrElse Not reason.Contains("3DFACE", StringComparison.Ordinal) OrElse Not solidBefore.SequenceEqual(File.ReadAllBytes(solid)) Then Throw New Exception("3D DWG-d ei tohi vaikimisi tasandada ega luua poolikut väljundit.")
                End If
            Next
            Dim invalid = Path.Combine(folder, "broken.dwg"), rejected = Path.Combine(folder, "rejected.dxf")
            File.WriteAllText(invalid, "not DWG")
            Dim failure As String = Nothing
            If DxfSorter.NativeDwgConversion.TryConvert(invalid, rejected, failure) OrElse File.Exists(rejected) OrElse String.IsNullOrWhiteSpace(failure) Then Throw New Exception("Vigane DWG peab tagastama põhjuse ilma pooliku väljundita.")
            Console.WriteLine("PASS: native ACadSharp DWG 2000/2013, geomeetria, ühikud, Unicode, ploki atribuut ja paigutus, algfail ning ülekirjutamise kaitse.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub
End Module
