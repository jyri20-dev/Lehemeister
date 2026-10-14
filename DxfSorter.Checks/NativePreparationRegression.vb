Imports System.IO
Imports System.Text
Imports System.Globalization
Friend Module NativePreparationRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "NativePreparation-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim source = Path.Combine(folder, "source.dxf"), output = Path.Combine(folder, "prepared.dxf")
            Dim original As New netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2010)
            Dim circle As New netDxf.Entities.Circle(New netDxf.Vector3(-20, 30, 0), 5) With {.Normal = New netDxf.Vector3(0, 0, -1)}
            Dim arc As New netDxf.Entities.Arc(New netDxf.Vector3(-40, 50, 0), 10, 10, 130) With {.Normal = New netDxf.Vector3(0, 0, -1)}
            original.Entities.Add(circle) : original.Entities.Add(arc)
            original.Entities.Add(New netDxf.Entities.MText("PART_NAME=ÄÕ-ring", New netDxf.Vector3(20, 40, 0), 3))
            original.Save(source)
            Dim before = File.ReadAllBytes(source)
            If Not DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(source, output) Then Throw New Exception("Tasapinnalised pööratud ringid/kaared peavad paranduma ilma mootorita.")
            If Not before.SequenceEqual(File.ReadAllBytes(source)) Then Throw New Exception("Algfail muutus.")
            If DxfSorter.DxfPreparation.NeedsNormalization(output) Then Throw New Exception("Valmis fail ei tohi uuesti mootoriakent avada.")
            Dim actual = netDxf.DxfDocument.Load(output)
            If actual Is Nothing OrElse actual.Entities.All.Count() <> 3 Then Throw New Exception("Objektid ja infotekst peavad säilima.")
            Dim correctedCircle = actual.Entities.Circles.Single()
            If correctedCircle.Center.X <> circle.Center.X OrElse correctedCircle.Center.Y <> 30 OrElse correctedCircle.Radius <> 5 OrElse correctedCircle.Normal.Z <> 1 Then Throw New Exception("Ringi WCS-keskpunkt ja täpne raadius peavad säilima.")
            Dim correctedArc = actual.Entities.Arcs.Single()
            If Math.Abs(correctedArc.Center.X - arc.Center.X) > 0.000001 OrElse Math.Abs(correctedArc.StartAngle - 50) > 0.000001 OrElse Math.Abs(correctedArc.EndAngle - 170) > 0.000001 Then Throw New Exception("Kaare asukoht ja pööratud nurgad peavad säilima.")
            If actual.Entities.MTexts.Single().Value <> "PART_NAME=ÄÕ-ring" Then Throw New Exception("Unicode-infotekst peab säilima.")
            ' UTF-8 BOM-iga sama fail (AutoCAD 2007+): BOM ei ole struktuuriviga, täpne ettevalmistus annab sama väljundi ja BOM jääb alles.
            Dim bom = New Byte() {&HEF, &HBB, &HBF}
            Dim bomSource = Path.Combine(folder, "bom.dxf"), bomOutput = Path.Combine(folder, "bom-prepared.dxf")
            File.WriteAllBytes(bomSource, bom.Concat(before).ToArray())
            If Not DxfSorter.DxfPreparation.NeedsNormalization(bomSource) Then Throw New Exception("BOM-iga fail: pööratud ringid/kaared vajavad ettevalmistust.")
            If Not DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(bomSource, bomOutput) Then Throw New Exception("BOM-iga UTF-8 DXF peab saama täpse ettevalmistuse, mitte minema CAD-mootorisse.")
            If Not bom.Concat(File.ReadAllBytes(output)).SequenceEqual(File.ReadAllBytes(bomOutput)) Then Throw New Exception("BOM-iga faili väljund peab olema sama mis ilma BOM-ita, BOM alles.")
            Try
                DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(source, output)
                Throw New Exception("Väljundit ei tohi üle kirjutada.")
            Catch ex As IOException
            End Try
            Dim rawLines = Encoding.UTF8.GetString(before).Replace(vbCr, "").Split(ChrW(10)).ToList()
            Dim circleStart = rawLines.FindIndex(Function(line) line.Trim() = "CIRCLE")
            Dim normalX = circleStart + 1
            While rawLines(normalX).Trim() <> "210" : normalX += 2 : End While
            rawLines(normalX + 1) = "0.00000001"
            Dim tilted = Path.Combine(folder, "tilted.dxf"), tiltedOutput = Path.Combine(folder, "tilted-output.dxf")
            File.WriteAllText(tilted, String.Join(vbLf, rawLines), New UTF8Encoding(False))
            If DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(tilted, tiltedOutput) OrElse File.Exists(tiltedOutput) Then Throw New Exception("Ka väike kalle peab minema üldisesse ettevalmistusse, mitte muutuma täpseks nimetatud teisenduses.")
            rawLines.RemoveRange(normalX, 2)
            File.WriteAllText(tilted, String.Join(vbLf, rawLines), New UTF8Encoding(False))
            If DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(tilted, tiltedOutput) OrElse File.Exists(tiltedOutput) Then Throw New Exception("Poolik tasandisuuna vektor peab minema üldisesse ettevalmistusse.")
            original.Entities.Add(New netDxf.Entities.Point(New netDxf.Vector3(0, 0, 0)))
            original.Save(source)
            Dim rejected = Path.Combine(folder, "not-created.dxf")
            If DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(source, rejected) OrElse File.Exists(rejected) Then Throw New Exception("Muud toetamata objektid peavad minema üldisesse ettevalmistusse.")
            Console.WriteLine("PASS: mootorita ringide/kaarte täpne ettevalmistus (ka UTF-8 BOM-iga), Unicode, algfail ja ülekirjutamise kaitse.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub
End Module
