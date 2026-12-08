Imports System.Globalization
Imports System.IO
Imports DxfSorter.StepImport
Imports DxfSorter.Bending
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables
Imports netDxf.Units

Friend Module FlatDxfProfileRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "flat-profile-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim fileName = Path.Combine(folder, "flat.dxf")
            Dim doc = Outline(DrawingUnits.Millimeters)
            Dim bend As New Layer("paindejooned") With {.Color = AciColor.Green}
            ' Kihilt pärit ACI 3, otse määratud RGB-roheline, katkestatud paindejoon ühel sirgel.
            doc.Entities.Add(New Line(New Vector2(30, 0), New Vector2(30, 12)) With {.Layer = bend})
            doc.Entities.Add(New Line(New Vector2(30, 20), New Vector2(30, 12)) With {.Layer = bend})
            doc.Entities.Add(New Line(New Vector2(80, 20), New Vector2(80, 0)) With {.Color = New AciColor(CByte(0), CByte(128), CByte(0))})
            Dim found = Read(doc, fileName)
            If Not found.StripWidths.SequenceEqual({30.0, 50.0, 40.0}) OrElse Not found.BendPositions.SequenceEqual({30.0, 80.0}) OrElse
                found.FlatLength <> 120 OrElse found.Width <> 20 OrElse found.AssumedMillimeters Then
                Throw New Exception("DXF-i rohelised paindejooned või pinnalaotuse mõõdud ei klapi.")
            End If

            Dim imperial = Outline(DrawingUnits.Inches)
            imperial.Entities.Add(New Line(New Vector2(40, 0), New Vector2(40, 20)) With {.Layer = New Layer(FlatPatternExport.BendLayer) With {.Color = AciColor.Yellow}})
            found = Read(imperial, fileName)
            If Math.Abs(found.Width - 508) > 0.0001 OrElse Math.Abs(found.BendPositions.Single() - 1016) > 0.0001 Then
                Throw New Exception("DXF-i tollmõõt ei muutunud millimeetriteks.")
            End If

            Dim unitless = Outline(DrawingUnits.Unitless)
            unitless.Entities.Add(New Line(New Vector2(60, 0), New Vector2(60, 20)) With {.Color = AciColor.Green})
            If Not Read(unitless, fileName).AssumedMillimeters Then Throw New Exception("Ühikuta DXF-i eeldus puudub.")

            Dim incomplete = Outline(DrawingUnits.Millimeters)
            incomplete.Entities.Add(New Line(New Vector2(60, 0), New Vector2(60, 19)) With {.Color = AciColor.Green})
            ExpectRejected(incomplete, fileName, "vastasservani")

            Dim withHole = Outline(DrawingUnits.Millimeters)
            withHole.Entities.Add(New Line(New Vector2(60, 0), New Vector2(60, 20)) With {.Color = AciColor.Green})
            withHole.Entities.Add(New Circle(New Vector2(30, 10), 3))
            ExpectRejected(withHole, fileName, "sirglõikudest")

            Dim crossing = Outline(DrawingUnits.Millimeters)
            crossing.Entities.Add(New Line(New Vector2(60, 0), New Vector2(60, 20)) With {.Color = AciColor.Green})
            crossing.Entities.Add(New Line(New Vector2(0, 10), New Vector2(120, 10)) With {.Color = AciColor.Green})
            ExpectRejected(crossing, fileName, "paralleelsed")

            Const angle As Double = Math.PI / 6
            Dim rotate = Function(x As Double, y As Double) New Vector2(300 + x * Math.Cos(angle) - y * Math.Sin(angle), -80 + x * Math.Sin(angle) + y * Math.Cos(angle))
            Dim tilted As New DxfDocument()
            tilted.DrawingVariables.InsUnits = DrawingUnits.Millimeters
            Dim corners = {rotate(0, 0), rotate(120, 0), rotate(120, 20), rotate(0, 20)}
            For i = 0 To 3
                tilted.Entities.Add(New Line(corners(i), corners((i + 1) Mod 4)))
            Next
            tilted.Entities.Add(New Line(rotate(45, 0), rotate(45, 20)) With {.Color = AciColor.Green})
            found = Read(tilted, fileName)
            If Math.Abs(found.BendPositions.Single() - 45) > 0.0001 OrElse Math.Abs(found.Width - 20) > 0.0001 Then
                Throw New Exception("Pööratud DXF-i pinnalaotuse mõõdud ei klapi.")
            End If

            VerifyTray(folder)
            VerifyTrayWithHoles(folder)
            VerifyLegacyVersions(folder)

            Console.WriteLine("PASS: pinnalaotuse DXF — rohelised ja ISO-paindejooned, avadega karp, mõõtühikud, R10/R12/R13/R14 ja mittetoetatud kuju tagasilükkamine.")
        Finally
            Directory.Delete(folder, recursive:=True)
        End Try
    End Sub

    Private Sub VerifyTrayWithHoles(folder As String)
        Dim doc As New DxfDocument
        doc.DrawingVariables.InsUnits = DrawingUnits.Millimeters
        Dim outline = {(25, 0), (110, 0), (110, 20), (150, 20), (150, 60), (110, 60),
            (110, 90), (25, 90), (25, 60), (0, 60), (0, 20), (25, 20)}
        doc.Entities.Add(New Polyline2D(outline.Select(Function(vertex) New Vector2(vertex.Item1, vertex.Item2)), True))
        doc.Entities.Add(New Circle(New Vector2(70, 8), 3))
        doc.Entities.Add(New Circle(New Vector2(132, 40), 4))
        Dim layer As New Layer("Bend Centerline (ISO)")
        For Each fold In {(25, 23, 25, 57), (110, 23, 110, 57), (28, 20, 107, 20), (28, 60, 107, 60)}
            doc.Entities.Add(New Line(New Vector2(fold.Item1, fold.Item2), New Vector2(fold.Item3, fold.Item4)) With {.Layer = layer})
        Next
        Dim found = Read(doc, Path.Combine(folder, "tray-with-holes.dxf"))
        If Not found.IsTray OrElse found.OriginalPattern.Holes.Count <> 2 OrElse found.OriginalPattern.BendLines.Count <> 4 OrElse
            found.OriginalPattern.BendLines(0).Length <> 34 Then
            Throw New Exception("Avadega DXF-ist ei leitud lühendatud ISO-paindejooni.")
        End If
        Dim primary As New FlatResult With {.Thickness = 2, .FlatLength = 153, .BendLines = {26.0, 112.0}, .OuterSegments = {1.0, 1.0, 1.0},
            .Angles = {75.0, 90.0}, .Ups = {True, True}, .InnerRadius = 2}
        Dim cross As New FlatResult With {.Thickness = 2, .FlatLength = 90, .BendLines = {20.0, 60.0}, .OuterSegments = {1.0, 1.0, 1.0},
            .Angles = {90.0, 90.0}, .Ups = {True, True}, .InnerRadius = 2}
        Dim adjusted = found.ResizeNativeTray(primary, cross)
        If adjusted Is Nothing OrElse adjusted.Pattern.BendLines(0).X1 <> 26 OrElse adjusted.Pattern.BendLines(0).Angle <> 75 OrElse
            adjusted.Pattern.BendLines(0).Length <> 34 OrElse adjusted.Pattern.Holes.Count <> 2 Then
            Throw New Exception("Muudetud kast ei säilitanud avasid ja paindejoonte algset ulatust.")
        End If
        Dim saved = adjusted.Export(folder, "tray-with-holes", True)
        Dim check = DxfStructureCheck.Load(saved)
        If Not check.Entities.Circles.Select(Function(hole) hole.Radius).SequenceEqual({3.0, 4.0}) OrElse
            check.Entities.Lines.Count(Function(line) line.Layer.Name = "BEND") <> 4 OrElse
            Not FlatDxfProfile.Load(saved).IsTray Then
            Throw New Exception("Uus DXF ei säilitanud avade läbimõõte või paindejooni.")
        End If

        doc.Entities.Remove(doc.Entities.Polylines2D.Single())
        doc.Entities.Add(New Polyline2D({New Vector2(0, 0), New Vector2(150, 0), New Vector2(150, 90), New Vector2(0, 90)}, True))
        ExpectRejected(doc, Path.Combine(folder, "without-corner-reliefs.dxf"), "nurgavabastused")
    End Sub

    Private Sub VerifyTray(folder As String)
        Dim records As New List(Of String)
        AddPairs(records, 0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1009", 0, "ENDSEC",
            0, "SECTION", 2, "TABLES", 0, "TABLE", 2, "LAYER", 70, 2,
            0, "LAYER", 2, "OUTER", 70, 0, 62, 7, 6, "CONTINUOUS", 0, "LAYER", 2, "FOLDS", 70, 0, 62, 3, 6, "CONTINUOUS",
            0, "ENDTAB", 0, "ENDSEC", 0, "SECTION", 2, "ENTITIES")
        For Each side In {(12.0, 0.0, 49.0, 0.0), (49.0, 0.0, 49.0, 8.0), (50.0, 9.0, 62.0, 9.0),
                (62.0, 9.0, 62.0, 30.0), (62.0, 30.0, 50.25, 30.0), (49.0, 31.25, 49.0, 42.0),
                (49.0, 42.0, 12.0, 42.0), (12.0, 42.0, 12.0, 31.5), (10.5, 30.0, 0.0, 30.0),
                (0.0, 30.0, 0.0, 9.0), (0.0, 9.0, 11.25, 9.0), (12.0, 8.25, 12.0, 0.0)}
            AddPairs(records, 0, "LINE", 8, "OUTER", 10, side.Item1, 20, side.Item2, 11, side.Item3, 21, side.Item4)
        Next
        For Each relief In {(12.0, 9.0, 0.75, -90, 180), (49.0, 9.0, 1.0, 0, 270), (49.0, 30.0, 1.25, 90, 360), (12.0, 30.0, 1.5, 180, 450)}
            AddPairs(records, 0, "ARC", 8, "OUTER", 10, relief.Item1, 20, relief.Item2, 40, relief.Item3, 50, relief.Item4, 51, relief.Item5)
        Next
        For Each marker In {(12.0, 9.75, 12.0, 28.5), (49.0, 10.0, 49.0, 28.75), (12.75, 9.0, 48.0, 9.0), (13.5, 30.0, 47.75, 30.0)}
            AddPairs(records, 0, "LINE", 8, "FOLDS", 10, marker.Item1, 20, marker.Item2, 11, marker.Item3, 21, marker.Item4)
        Next
        AddPairs(records, 0, "ENDSEC", 0, "EOF")
        Dim legacyFile = Path.Combine(folder, "rounded-tray.dxf")
        File.WriteAllLines(legacyFile, records)

        Dim tray = FlatDxfProfile.Load(legacyFile)
        If Not tray.IsTray OrElse Not tray.StripWidths.SequenceEqual({12.0, 37.0, 13.0}) OrElse
            Not tray.CrossStripWidths.SequenceEqual({9.0, 21.0, 12.0}) OrElse tray.OriginalPattern.Contours.Single().Vertices.Count <> 16 OrElse
            tray.OriginalPattern.BendLines.Count <> 4 Then
            Throw New Exception("R12 lahtilaotus ei säilitanud kasti nelja painet ja nurgavabastusi.")
        End If
        Dim primary As New FlatResult With {.Thickness = 2, .FlatLength = 72, .BendLines = {14.0, 54.0}, .OuterSegments = {1.0, 1.0, 1.0},
            .Angles = {90.0, 45.0}, .Ups = {True, False}, .InnerRadius = 2}
        Dim cross As New FlatResult With {.Thickness = 2, .FlatLength = 52, .BendLines = {11.0, 36.0}, .OuterSegments = {1.0, 1.0, 1.0},
            .Angles = {90.0, 90.0}, .Ups = {True, True}, .InnerRadius = 2}
        Dim adjusted = tray.ResizeTrayPattern(primary, cross)
        If adjusted.Width <> 72 OrElse adjusted.Height <> 52 OrElse adjusted.BendLines(1).X1 <> 54 OrElse
            adjusted.BendLines(1).Angle <> 45 OrElse adjusted.BendLines(1).Up OrElse adjusted.BendLines(0).Y1 <> 11.75 OrElse
            adjusted.Contours.Single().Vertices.Where(Function(v) v.Bulge < 0).Count() <> 4 Then
            Throw New Exception("Muudetud kast ei säilitanud paindejooni või nurgavabastusi.")
        End If
        Dim exported = StepFlatExport.Export(adjusted, folder, "updated-tray")
        Dim roundTrip = FlatDxfProfile.Load(exported)
        If Not roundTrip.IsTray OrElse roundTrip.BendPositions(0) <> 14 OrElse roundTrip.CrossBendPositions(1) <> 36 Then
            Throw New Exception("Muudetud kasti eksporditud DXF ei avanud sama geomeetriaga.")
        End If

        primary.BendLines = {0.5, 54.0}
        Try
            tray.ResizeTrayPattern(primary, cross)
            Throw New Exception("Programm lubas nurgavabastusel väljuda kasti kontuurist.")
        Catch ex As InvalidDataException When ex.Message.Contains("nurgavabastused", StringComparison.Ordinal)
        End Try
    End Sub

    ' netDxf ei loe AC1015-st vanemaid faile; painde kontroll peab need ise lugema (120 × 20 mm, painded 30 ja 80 mm juures).
    Private Sub VerifyLegacyVersions(folder As String)
        Dim header = Function(version As String) New Object() {0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, version, 0, "ENDSEC"}
        Dim bends = Function(subclass As Boolean)
                        Dim items As New List(Of Object)
                        For Each x In {30, 80}
                            items.AddRange({0, "LINE", 5, "2" & x.ToString(CultureInfo.InvariantCulture)})
                            If subclass Then items.AddRange({100, "AcDbEntity"})
                            items.AddRange({8, "PAINDED", 62, 3})
                            If subclass Then items.AddRange({100, "AcDbLine"})
                            items.AddRange({10, x, 20, 0, 30, 0, 11, x, 21, 20, 31, 0})
                        Next
                        Return items.ToArray()
                    End Function

        ' R14: LWPOLYLINE alamklassi märgenditega, kihitabel ja $INSUNITS.
        Dim r14 As New List(Of String)
        AddPairs(r14, header("AC1014"))
        r14.RemoveRange(r14.Count - 2, 2)
        AddPairs(r14, 9, "$INSUNITS", 70, 4, 0, "ENDSEC",
            0, "SECTION", 2, "TABLES", 0, "TABLE", 2, "LAYER", 5, "2", 100, "AcDbSymbolTable", 70, 2,
            0, "LAYER", 5, "10", 100, "AcDbSymbolTableRecord", 100, "AcDbLayerTableRecord", 2, "0", 70, 0, 62, 7, 6, "CONTINUOUS",
            0, "LAYER", 5, "11", 100, "AcDbSymbolTableRecord", 100, "AcDbLayerTableRecord", 2, "PAINDED", 70, 0, 62, 7, 6, "CENTER",
            0, "ENDTAB", 0, "ENDSEC", 0, "SECTION", 2, "ENTITIES",
            0, "LWPOLYLINE", 5, "20", 100, "AcDbEntity", 8, "0", 100, "AcDbPolyline", 90, 4, 70, 1, 43, 0,
            10, 0, 20, 0, 10, 120, 20, 0, 10, 120, 20, 20, 10, 0, 20, 20,
            0, "TEXT", 5, "21", 100, "AcDbEntity", 8, "0", 100, "AcDbText", 10, 5, 20, 5, 40, 2, 1, "PART-1")
        AddPairs(r14, bends(True))
        AddPairs(r14, 0, "ENDSEC", 0, "EOF")
        Dim found = LoadLines(Path.Combine(folder, "r14.dxf"), r14)
        If Not found.StripWidths.SequenceEqual({30.0, 50.0, 40.0}) OrElse found.Width <> 20 OrElse found.AssumedMillimeters OrElse
            Not found.SourceVersion.StartsWith("R14", StringComparison.Ordinal) Then
            Throw New Exception("DXF R14 (LWPOLYLINE) pinnalaotus ei avanud õigete mõõtudega.")
        End If

        ' R13: POLYLINE/VERTEX/SEQEND ja paberiruumi objekt, mida ei loeta.
        Dim r13 As New List(Of String)
        AddPairs(r13, header("AC1012"))
        AddPairs(r13, 0, "SECTION", 2, "ENTITIES", 0, "POLYLINE", 8, "0", 66, 1, 10, 0, 20, 0, 30, 0, 70, 1)
        For Each corner In {(0, 0), (120, 0), (120, 20), (0, 20)}
            AddPairs(r13, 0, "VERTEX", 8, "0", 10, corner.Item1, 20, corner.Item2, 30, 0)
        Next
        AddPairs(r13, 0, "SEQEND", 8, "0", 0, "CIRCLE", 8, "0", 67, 1, 10, 5, 20, 5, 40, 1)
        AddPairs(r13, bends(False))
        AddPairs(r13, 0, "ENDSEC", 0, "EOF")
        found = LoadLines(Path.Combine(folder, "r13.dxf"), r13)
        If Not found.BendPositions.SequenceEqual({30.0, 80.0}) OrElse Not found.AssumedMillimeters OrElse Not found.SourceVersion.StartsWith("R13", StringComparison.Ordinal) Then
            Throw New Exception("DXF R13 (POLYLINE) pinnalaotus ei avanud.")
        End If

        ' R10: kihitabel puudub, joontel on kõrgus väljal 38.
        Dim r10 As New List(Of String)
        AddPairs(r10, header("AC1006"))
        AddPairs(r10, 0, "SECTION", 2, "ENTITIES")
        For Each side In {(0, 0, 120, 0), (120, 0, 120, 20), (120, 20, 0, 20), (0, 20, 0, 0)}
            AddPairs(r10, 0, "LINE", 8, "KONTUUR", 38, 0, 10, side.Item1, 20, side.Item2, 11, side.Item3, 21, side.Item4)
        Next
        AddPairs(r10, bends(False))
        AddPairs(r10, 0, "ENDSEC", 0, "EOF")
        If Not LoadLines(Path.Combine(folder, "r10.dxf"), r10).StripWidths.SequenceEqual({30.0, 50.0, 40.0}) Then
            Throw New Exception("DXF R10 pinnalaotus ilma kihitabelita ei avanud.")
        End If

        ' Toetamata objekt annab versiooni ja objekti nimega teate; külgvaate lugeja jätab selle vahele.
        Dim spline = New List(Of String)(r13.Take(r13.Count - 4))
        AddPairs(spline, 0, "SPLINE", 8, "0", 70, 8, 71, 3, 0, "ENDSEC", 0, "EOF")
        Dim splineFile = Path.Combine(folder, "r13-spline.dxf")
        File.WriteAllLines(splineFile, spline)
        Try
            FlatDxfProfile.Load(splineFile)
            Throw New Exception("DXF R13 SPLINE võeti pinnalaotusena vastu.")
        Catch ex As InvalidDataException When ex.Message.Contains("DXF R13", StringComparison.Ordinal) AndAlso ex.Message.Contains("SPLINE", StringComparison.Ordinal)
        End Try
        Dim sideView = BendDxf.Load(splineFile, strict:=False)
        If sideView.Entities.Polylines2D.Count() <> 1 OrElse sideView.Entities.Lines.Count() <> 2 OrElse sideView.Entities.Circles.Any() Then
            Throw New Exception("Külgvaate lugeja ei jätnud R13 toetamata objekti vahele.")
        End If

        Dim tooOld = Path.Combine(folder, "r9.dxf")
        File.WriteAllLines(tooOld, {"0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1004", "0", "ENDSEC", "0", "EOF"})
        Try
            FlatDxfProfile.Load(tooOld)
            Throw New Exception("R10-st vanem DXF ei andnud selget teadet.")
        Catch ex As InvalidDataException When ex.Message.Contains("vanem kui R10", StringComparison.Ordinal)
        End Try
    End Sub

    Private Function LoadLines(fileName As String, lines As List(Of String)) As FlatDxfProfile
        File.WriteAllLines(fileName, lines)
        Return FlatDxfProfile.Load(fileName)
    End Function

    Private Sub AddPairs(target As List(Of String), ParamArray values As Object())
        target.AddRange(values.Select(Function(value) Convert.ToString(value, CultureInfo.InvariantCulture)))
    End Sub

    Private Function Outline(units As DrawingUnits) As DxfDocument
        Dim doc As New DxfDocument()
        doc.DrawingVariables.InsUnits = units
        Dim points = {New Vector2(0, 0), New Vector2(120, 0), New Vector2(120, 20), New Vector2(0, 20)}
        doc.Entities.Add(New Polyline2D(points.Select(Function(p) New Polyline2DVertex(p.X, p.Y)), True))
        Return doc
    End Function

    Private Function Read(doc As DxfDocument, fileName As String) As FlatDxfProfile
        If Not doc.Save(fileName) Then Throw New Exception("Pinnalaotuse DXF-i näidist ei saanud kirjutada.")
        Return FlatDxfProfile.Load(fileName)
    End Function

    Private Sub ExpectRejected(doc As DxfDocument, fileName As String, reason As String)
        Try
            Read(doc, fileName)
            Throw New Exception("Programm võttis vastu mittetoetatud pinnalaotuse.")
        Catch ex As InvalidDataException When ex.Message.Contains(reason, StringComparison.Ordinal)
        End Try
    End Sub
End Module
