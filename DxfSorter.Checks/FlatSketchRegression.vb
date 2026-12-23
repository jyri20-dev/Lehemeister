Imports System.IO
Imports DxfSorter.Bending

''' <summary>Joonestus (1.22.0): lahtilaotus pealtvaates – plaat, neli paindejoont ja nurga töötlus igas ristumiskohas.
''' Kontrollib nurga lõikekujude pindala (sälk, ruut, ümar auk, kinnine nurk), kaari kontuuris, painutatud tahkist ning seda,
''' et salvestatud DXF (paindejoonte kihiga) loetakse samade painetega tagasi.</summary>
Friend Module FlatSketchRegression
    Private Function Tray(relief As SketchRelief, Optional size As Double = 0) As FlatSketch
        Dim sketch As New FlatSketch With {.Name = "kandik", .Thickness = 3, .DefaultRelief = relief}
        sketch.SetRectangle(289, 289)
        For Each line In {(0.0, 28.0, 289.0, 28.0), (0.0, 261.0, 289.0, 261.0), (28.0, 0.0, 28.0, 289.0), (261.0, 0.0, 261.0, 289.0)}
            sketch.Bends.Add(New SketchBend With {.X1 = line.Item1, .Y1 = line.Item2, .X2 = line.Item3, .Y2 = line.Item4, .Angle = 90, .Up = False, .Radius = 5})
        Next
        sketch.RefreshCorners()
        For Each corner In sketch.Corners
            corner.Size = size
        Next
        Return sketch
    End Function

    Private Function AreaOf(blank As FlatBlank) As Double
        ' Kontuuri pindala: sirged kingapaela valemiga, kaare segment eraldi.
        Dim sum = 0.0
        For Each s In blank.Contour
            sum += (s.X1 * s.Y2 - s.X2 * s.Y1) / 2
            If s.IsArc Then
                Dim sweep = s.A1 - s.A0
                While sweep <= 0 : sweep += 2 * Math.PI : End While
                Dim cap = s.R * s.R / 2 * (sweep - Math.Sin(sweep))
                Dim forward = Math.Abs(s.CX + s.R * Math.Cos(s.A0) - s.X1) < 0.001 AndAlso Math.Abs(s.CY + s.R * Math.Sin(s.A0) - s.Y1) < 0.001
                sum += If(forward, cap, -cap)
            End If
        Next
        Return Math.Abs(sum)
    End Function

    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "Joonestus-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim full = 289.0 * 289.0
            Dim plain = Tray(SketchRelief.Keep)
            If plain.Corners.Count <> 4 Then Throw New Exception("Nelja paindejoonega plaadil peab olema 4 nurka, on " & plain.Corners.Count)
            Dim kept = plain.Build()
            If kept.Problem <> "" OrElse Math.Abs(AreaOf(kept.Blank) - full) > 0.01 OrElse kept.Marks.Count <> 4 Then Throw New Exception("Muutmata nurgad: plaat jääb terveks ja 4 painet. " & kept.Problem)

            Dim notch = Tray(SketchRelief.Notch).Build()
            If notch.Problem <> "" OrElse Math.Abs(AreaOf(notch.Blank) - (full - 4 * 28 * 28)) > 0.01 OrElse notch.Blank.Contour.Count <> 12 Then
                Throw New Exception("Sälk: pindala " & AreaOf(notch.Blank) & ", lõike " & If(notch.Blank Is Nothing, -1, notch.Blank.Contour.Count) & ". " & notch.Problem)
            End If
            If notch.Marks.Any(Function(m) Math.Abs(m.Length - 233) > 0.01) Then Throw New Exception("Sälguga plaadil on paindejoone pikkus 233 (sälgust sälguni).")

            Dim square = Tray(SketchRelief.Square, 10).Build()
            If square.Problem <> "" OrElse Math.Abs(AreaOf(square.Blank) - (full - 4 * (28 * 28 + 75))) > 0.01 Then Throw New Exception("Ruut 10: pindala " & AreaOf(square.Blank) & ". " & square.Problem)

            Dim round = Tray(SketchRelief.Round, 10).Build()
            Dim roundArcs = round.Blank.Contour.Where(Function(s) s.IsArc).ToList()
            If round.Problem <> "" OrElse roundArcs.Count <> 4 OrElse roundArcs.Any(Function(s) Math.Abs(s.R - 5) > 0.0001) OrElse
                Math.Abs(AreaOf(round.Blank) - (full - 4 * (28 * 28 + 0.75 * Math.PI * 25))) > 0.05 Then
                Throw New Exception("Ümar auk Ø10: kaari " & roundArcs.Count & ", pindala " & AreaOf(round.Blank) & " (ootus " & (full - 4 * (28 * 28 + 0.75 * Math.PI * 25)) & "). " & round.Problem)
            End If

            Dim closedSketch = Tray(SketchRelief.Closed)
            Dim closed = closedSketch.Build()
            Dim zone = closedSketch.HalfZone(closedSketch.Bends(0))
            Dim tips = closed.Blank.Contour.Where(Function(s) s.IsArc).ToList()
            Dim closedArea = AreaOf(closed.Blank)
            If closed.Problem <> "" OrElse tips.Count <> 4 OrElse tips.Any(Function(s) Math.Abs(s.R - 0.3) > 0.0001) OrElse
                Not (closedArea < full - 4 * 28 * 28 - 1 AndAlso closedArea > full - 4 * (28 * 28 + 3 * zone * zone)) Then
                Throw New Exception("Kinnine nurk: tipukaari " & tips.Count & ", pindala " & closedArea & ". " & closed.Problem)
            End If

            ' Igast kujust peab saama painutatud tahkise (nurk mudelis lihtsustatud) ja töökoja laotuse.
            For Each relief In {SketchRelief.Notch, SketchRelief.Square, SketchRelief.Round, SketchRelief.Closed}
                Dim built = Tray(relief).Build()
                Dim stepFile = Path.Combine(folder, relief.ToString() & ".step")
                Dim report As New BentSolidReport With {.SimplifyCorners = True}
                If BentSolidStep.Write(stepFile, "kandik", built.Blank.Contour, built.Blank.Holes, built.Marks, 3, report, built.Blank.Cutouts) <= 0 Then
                    Throw New Exception("Nurga kujuga " & relief.ToString() & " peab painutatud tahkis tekkima.")
                End If
            Next

            ' Salvestatud DXF loetakse samade painetega tagasi (paindejoonte kiht, nurk ja raadius tekstist, paksus t=3).
            Dim file = Path.Combine(folder, "kandik.dxf")
            Dim source = Tray(SketchRelief.Round, 10)
            source.Holes.Add(New SketchHole With {.X = 144.5, .Y = 144.5, .Diameter = 20})
            source.Save(file, False)
            Dim sheet = DrawingSheetBends.Read(file)
            If sheet.Blank Is Nothing OrElse sheet.Marks.Count <> 4 OrElse sheet.Marks.Any(Function(m) m.Up OrElse Math.Abs(m.Angle - 90) > 0.001 OrElse Math.Abs(m.Radius - 5) > 0.001) OrElse
                Math.Abs(sheet.Facts.Thickness - 3) > 0.001 OrElse sheet.Blank.Holes.Count <> 1 Then
                Throw New Exception("Salvestatud laotus peab tagasi tulema 4 paindega (alla, 90°, R5), paksusega 3 ja ühe avaga: " & String.Join(" / ", sheet.Notes))
            End If
            Dim again = FlatSketch.FromFile(file)
            If again.Bends.Count <> 4 OrElse again.Corners.Count <> 4 OrElse again.Corners.Any(Function(c) c.Relief <> SketchRelief.Keep) OrElse Math.Abs(again.Thickness - 3) > 0.001 Then
                Throw New Exception("Joonis muutmiseks: 4 painet, 4 muutmata nurka ja paksus 3; on " & again.Bends.Count & " / " & again.Corners.Count)
            End If
            ' Laetud joonisel on sälgud juba sees: ruudu lisamine samasse nurka ei tohi midagi katki teha.
            For Each corner In again.Corners
                corner.Relief = SketchRelief.Square
                corner.Size = 14
            Next
            Dim edited = again.Build()
            If edited.Problem <> "" OrElse Not (AreaOf(edited.Blank) < AreaOf(sheet.Blank) - 4 * 20) Then Throw New Exception("Laetud joonise nurkadesse ruudu lisamine: " & edited.Problem & " pindala " & AreaOf(edited.Blank))
            Console.WriteLine("PASS: joonestus: plaat nelja paindejoonega, nurga töötlus (sälk, ruut, ümar auk, kinnine nurk), tahkis igast kujust, DXF edasi-tagasi.")
        Finally
            Try
                Directory.Delete(folder, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub
End Module
