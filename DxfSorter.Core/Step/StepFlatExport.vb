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
                File.Move(temporary, target)
            Finally
                If created Then File.Delete(temporary)
            End Try
            Return target
        End Function
    End Module
End Namespace
