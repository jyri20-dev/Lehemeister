Imports System.Globalization
Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

Namespace StepImport

    ' STEP-i lahtilaotuse DXF: kontuurid ja avad kihil "0" (suletud polüjooned kaartega, täisringid CIRCLE-ina), painde jooned kihil "BEND"
    ' (kollane). Millimeetrid. Olemasolevat faili üle ei kirjutata.
    Public Module StepFlatExport
        Public Const BendLayer As String = "BEND"

        Public Function FileNameFor(baseName As String, pattern As FlatPattern) As String
            Dim clean = Drawing.CleanName(If(String.IsNullOrWhiteSpace(baseName), "lahtilaotus", baseName.Trim()))
            If OutputNaming.KeepOriginalName Then Return clean & ".dxf"
            Return clean & "_" & pattern.Thickness.ToString("0.##", CultureInfo.InvariantCulture) & "mm_" & pattern.Width.ToString("0.##", CultureInfo.InvariantCulture) & "x" & pattern.Height.ToString("0.##", CultureInfo.InvariantCulture) & ".dxf"
        End Function

        Public Function Export(pattern As FlatPattern, folder As String, baseName As String, Optional includeMarkings As Boolean = True) As String
            If pattern Is Nothing OrElse pattern.Contours.Count = 0 Then Throw New ArgumentException("Lahtilaotus puudub.")
            Directory.CreateDirectory(folder)
            Dim target = System.IO.Path.Combine(folder, FileNameFor(baseName, pattern))
            If File.Exists(target) Then Throw New IOException("Fail on juba olemas: " & target)
            Dim document As New DxfDocument(Header.DxfVersion.AutoCad2000)
            document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
            Dim bend As New Layer(BendLayer) With {.Color = AciColor.Yellow}
            document.Layers.Add(bend)
            ' Nullpunkt lahtilaotuse vasakusse alumisse nurka.
            Dim ox = pattern.MinX, oy = pattern.MinY
            Dim count = 0
            For Each contour In pattern.Contours.Concat(pattern.Holes)
                Dim v = contour.Vertices
                If v.Count < 2 Then Continue For
                If v.Count = 2 AndAlso Math.Abs(Math.Abs(v(0).Bulge) - 1) < 0.000001 AndAlso Math.Abs(v(0).Bulge - v(1).Bulge) < 0.000001 Then
                    Dim radius = Math.Sqrt((v(1).X - v(0).X) ^ 2 + (v(1).Y - v(0).Y) ^ 2) / 2
                    document.Entities.Add(New Circle(New Vector2((v(0).X + v(1).X) / 2 - ox, (v(0).Y + v(1).Y) / 2 - oy), radius))
                Else
                    document.Entities.Add(New Polyline2D(v.Select(Function(p) New Polyline2DVertex(p.X - ox, p.Y - oy, p.Bulge)), True))
                End If
                count += 1
            Next
            Dim markings = If(includeMarkings, pattern.MarkingLines, Array.Empty(Of FlatBendLine)())
            For Each line In markings
                document.Entities.Add(New Line(New Vector2(line.X1 - ox, line.Y1 - oy), New Vector2(line.X2 - ox, line.Y2 - oy)) With {.Layer = bend})
            Next
            ' Avalda DXF alles pärast seda, kui sama faili sisu saab uuesti avada.
            Dim temporary = Path.Combine(folder, ".step-" & Guid.NewGuid().ToString("N") & ".dxf")
            Dim created = False
            Try
                Using stream As New FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                    created = True
                    If Not document.Save(stream) Then Throw New IOException("DXF-i kirjutamine ebaõnnestus: " & target)
                End Using
                Dim reopened = DxfDocument.Load(temporary)
                If reopened Is Nothing OrElse reopened.Entities.Lines.Count() <> markings.Count OrElse reopened.Entities.Polylines2D.Count() + reopened.Entities.Circles.Count() <> count Then
                    Throw New IOException("Kirjutatud DXF-i kontroll ebaõnnestus: " & target)
                End If
                ' Lõikefail peab olema täpselt arvutatud kontuur: iga tipp, kaar, ava ja paindejoon samas kohas.
                Dim mismatch = CompareGeometry(document, reopened)
                If mismatch IsNot Nothing Then Throw New IOException("Kirjutatud DXF erineb arvutatud lahtilaotusest (" & mismatch & "): " & target)
                File.Move(temporary, target)
            Finally
                If created Then File.Delete(temporary)
            End Try
            Return target
        End Function

        ''' <summary>Esimene erinevus kirjutatud ja uuesti loetud dokumendi vahel (0,001 mm täpsusega) või Nothing.</summary>
        Friend Function CompareGeometry(written As DxfDocument, reopened As DxfDocument) As String
            Const tolerance As Double = 0.001
            Dim near = Function(a As Double, b As Double) Math.Abs(a - b) <= tolerance
            Dim writtenPolylines = written.Entities.Polylines2D.ToList(), readPolylines = reopened.Entities.Polylines2D.ToList()
            For i = 0 To writtenPolylines.Count - 1
                Dim a = writtenPolylines(i).Vertexes, b = readPolylines(i).Vertexes
                If a.Count <> b.Count OrElse writtenPolylines(i).IsClosed <> readPolylines(i).IsClosed Then Return "kontuur " & (i + 1).ToString(CultureInfo.InvariantCulture) & " tippude arv"
                For j = 0 To a.Count - 1
                    If Not near(a(j).Position.X, b(j).Position.X) OrElse Not near(a(j).Position.Y, b(j).Position.Y) OrElse Not near(a(j).Bulge, b(j).Bulge) Then
                        Return "kontuur " & (i + 1).ToString(CultureInfo.InvariantCulture) & " tipp " & (j + 1).ToString(CultureInfo.InvariantCulture)
                    End If
                Next
            Next
            Dim writtenCircles = written.Entities.Circles.ToList(), readCircles = reopened.Entities.Circles.ToList()
            For i = 0 To writtenCircles.Count - 1
                If Not near(writtenCircles(i).Center.X, readCircles(i).Center.X) OrElse Not near(writtenCircles(i).Center.Y, readCircles(i).Center.Y) OrElse
                    Not near(writtenCircles(i).Radius, readCircles(i).Radius) Then Return "ümar ava " & (i + 1).ToString(CultureInfo.InvariantCulture)
            Next
            Dim writtenLines = written.Entities.Lines.ToList(), readLines = reopened.Entities.Lines.ToList()
            For i = 0 To writtenLines.Count - 1
                If Not near(writtenLines(i).StartPoint.X, readLines(i).StartPoint.X) OrElse Not near(writtenLines(i).StartPoint.Y, readLines(i).StartPoint.Y) OrElse
                    Not near(writtenLines(i).EndPoint.X, readLines(i).EndPoint.X) OrElse Not near(writtenLines(i).EndPoint.Y, readLines(i).EndPoint.Y) OrElse
                    Not String.Equals(readLines(i).Layer.Name, BendLayer, StringComparison.OrdinalIgnoreCase) Then Return "paindejoon " & (i + 1).ToString(CultureInfo.InvariantCulture)
            Next
            Return Nothing
        End Function
    End Module
End Namespace
