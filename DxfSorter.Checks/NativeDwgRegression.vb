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
            SplineInBlockDwg(folder)
            DuplicateViewports(folder)
            Console.WriteLine("PASS: native ACadSharp DWG 2000/2013, geomeetria, ühikud, Unicode, ploki atribuut ja paigutus, algfail, ülekirjutamise kaitse, tiitelploki SPLINE ning sama nimega VPORT-kirjed.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    ' Päris AutoCADi joonised (14.12.2026, 1.12.22): jagatud ekraani seadistused on mitu sama nimega VPORT-kirjet (L2, L2, ...). ACadSharp
    ' kirjutab need DXF-i, kuid taaslugemine kukkus ("*Active" puudub) ja eraldaja lükkas DWG tagasi. DropDuplicateViewports jätab korduvad
    ' kirjed välja (esimene ja *Active jäävad), kirjete arv parandatakse ja DXF loetakse tagasi koos geomeetriaga.
    Private Sub DuplicateViewports(folder As String)
        Dim source = Path.Combine(folder, "vports.dxf")
        Dim document As New ACadSharp.CadDocument()
        document.Entities.Add(New ACadSharp.Entities.Line With {.StartPoint = New CSMath.XYZ(0, 0, 0), .EndPoint = New CSMath.XYZ(25, 0, 0)})
        ACadSharp.IO.DxfWriter.Write(source, document, False)
        Dim lines = File.ReadAllText(source, Encoding.Latin1).Replace(vbCr, "").Split(ChrW(10)).ToList()
        Dim start = -1
        For i = 0 To lines.Count - 2 Step 2
            If lines(i).Trim() = "0" AndAlso lines(i + 1).Trim() = "VPORT" AndAlso i >= 4 AndAlso lines(i - 1).Trim() <> "VPORT" Then start = i : Exit For
        Next
        If start < 0 Then Throw New Exception("Testi DXF-is ei ole VPORT-kirjet.")
        Dim finish = start + 2
        While lines(finish).Trim() <> "0" : finish += 2 : End While
        Dim entry = lines.GetRange(start, finish - start)
        Dim copies As New List(Of String)
        For Each handle In {"FFF1", "FFF2", "FFF3"}
            Dim copy = entry.ToList()
            For k = 0 To copy.Count - 2 Step 2
                If copy(k).Trim() = "5" Then copy(k + 1) = handle
                If copy(k).Trim() = "2" Then copy(k + 1) = If(handle = "FFF3", "L4", "L2")
            Next
            copies.AddRange(copy)
        Next
        lines.InsertRange(start, copies)
        File.WriteAllText(source, String.Join(vbLf, lines), Encoding.Latin1)
        Dim failed = False
        Try
            ACadSharp.IO.DxfReader.Read(source)
        Catch ex As KeyNotFoundException
            failed = True
        End Try
        If Not failed Then Throw New Exception("Test peab looma DXF-i, mille ACadSharp 3.8.0 taaslugemine kukub.")
        If DxfSorter.NativeDwgConversion.DropDuplicateViewports(source) <> 1 Then Throw New Exception("Üks korduv VPORT-kirje (L2) tuleb välja jätta.")
        Dim reread = ACadSharp.IO.DxfReader.Read(source)
        If reread.Entities.OfType(Of ACadSharp.Entities.Line)().Count() <> 1 OrElse Not reread.VPorts.Contains("*Active") OrElse Not reread.VPorts.Contains("L2") OrElse Not reread.VPorts.Contains("L4") Then Throw New Exception("Geomeetria, *Active ja esimesed vaateakna seadistused peavad säilima.")
        If DxfSorter.NativeDwgConversion.DropDuplicateViewports(source) <> 0 Then Throw New Exception("Teisel korral pole midagi välja jätta.")
    End Sub

    ' Päris AutoCAD 2026 (AC1032) joonis 26.11.2026: tiitelploki logo on 31 SPLINE-i plokis "Stamp". ACadSharp luges ja kirjutas kõik
    ' korrektselt, kuid netDxf ei lugenud ploki SPLINE-i (ArgumentOutOfRange ReadSpline-is) ja "sõltumatu netDxf kontroll" lükkas kogu
    ' DWG vaikselt tagasi; peaaken avas puhastaja ja 22 positsiooni jäid eraldamata. Nüüd on netDxf-i taaslugemine ainult logiteade:
    ' teisendus peab õnnestuma ja eraldaja (oma tekstilugeja) peab mudeliruumi detaili leidma, sõltumata sellest, kas netDxf faili loeb.
    Private Sub SplineInBlockDwg(folder As String)
        Dim dwg = Path.Combine(folder, "stamp-spline.dwg"), output = Path.Combine(folder, "stamp-spline.dxf")
        Dim doc As New ACadSharp.CadDocument()
        doc.Header.Version = ACadSharp.ACadVersion.AC1032
        doc.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Millimeters
        Dim cut As New ACadSharp.Tables.Layer("CUT")
        doc.Layers.Add(cut)
        For Each segment In {((0.0, 0.0), (100.0, 0.0)), ((100.0, 0.0), (100.0, 60.0)), ((100.0, 60.0), (0.0, 60.0)), ((0.0, 60.0), (0.0, 0.0))}
            doc.ModelSpace.Entities.Add(New ACadSharp.Entities.Line With {.StartPoint = New CSMath.XYZ(segment.Item1.Item1, segment.Item1.Item2, 0), .EndPoint = New CSMath.XYZ(segment.Item2.Item1, segment.Item2.Item2, 0), .Layer = cut})
        Next
        doc.ModelSpace.Entities.Add(New ACadSharp.Entities.MText With {.Value = "PART_NAME=Logo-1\PQUANTITY=2\PTHICKNESS=4", .InsertPoint = New CSMath.XYZ(50, 30, 0), .Height = 3})
        Dim stamp As New ACadSharp.Tables.BlockRecord("Stamp")
        Dim logo As New ACadSharp.Entities.Spline With {.Degree = 3}
        For Each point In {New CSMath.XYZ(0, 0, 0), New CSMath.XYZ(5, 8, 0), New CSMath.XYZ(12, 3, 0), New CSMath.XYZ(20, 9, 0), New CSMath.XYZ(27, 1, 0)}
            logo.ControlPoints.Add(point)
        Next
        For Each knot In {0.0, 0.0, 0.0, 0.0, 0.5, 1.0, 1.0, 1.0, 1.0}
            logo.Knots.Add(knot)
        Next
        stamp.Entities.Add(logo)
        stamp.Entities.Add(New ACadSharp.Entities.Line With {.StartPoint = New CSMath.XYZ(0, -5, 0), .EndPoint = New CSMath.XYZ(30, -5, 0)})
        doc.BlockRecords.Add(stamp)
        doc.ModelSpace.Entities.Add(New ACadSharp.Entities.Insert(stamp) With {.InsertPoint = New CSMath.XYZ(200, 0, 0)})
        ACadSharp.IO.DwgWriter.Write(dwg, doc)
        Dim reason As String = Nothing, skipped As String = Nothing, geometry As String = Nothing, messages As New List(Of String)
        If Not DxfSorter.NativeDwgConversion.TryConvertForExtraction(dwg, output, reason, skipped, geometry, Sub(message) messages.Add(message)) Then Throw New Exception("Tiitelploki SPLINE ei tohi DWG teisendust tagasi lükata: " & reason)
        If skipped IsNot Nothing OrElse geometry IsNot Nothing Then Throw New Exception("Ploki SPLINE on toetatud objekt, midagi ei tohi välja jääda: " & skipped)
        If netDxf.DxfDocument.Load(output) Is Nothing AndAlso Not messages.Any(Function(m) m.Contains("netDxf ei lugenud", StringComparison.Ordinal)) Then Throw New Exception("netDxf-i lugemise tõrge peab jõudma logisse.")
        Dim drawing As New DxfSorter.Drawing(output)
        If drawing.Parts.Count <> 1 OrElse drawing.Parts(0).Name <> "Logo-1" OrElse drawing.Parts(0).Status <> "Valmis" OrElse drawing.Parts(0).Thickness <> "4" Then Throw New Exception("Tiitelploki SPLINE-iga DWG-st peab detail eralduma: " & String.Join("; ", drawing.Parts.Select(Function(p) p.Name & " " & p.Status)))
    End Sub
End Module
