Imports System.IO
Imports DxfSorter.Bending
Imports netDxf
Imports netDxf.Entities

''' <summary>Joonisleht, kus lahtilaotuse vaate paindejoonel UP/DOWN märget ei ole (kasutaja 18.12.2026): vaate juures silt
''' "unfolded position", paindejoon servast servani (T-ühendus), kontuuris 0,08 vahe, nurk painutatud detaili külgvaatest
''' (lehe kaks serva paksuse kaugusel murduvad 40°), paksus tükireast "PL.4x60x200". Sünteetiline; kliendi joonist repos ei ole.
''' Sama fail ei tohi minna lahtilaotuse failiks (FlatBlank): suurim suletud kontuur on külgvaade ja ülejäänud jooned on väljas.</summary>
Friend Module PlainBendLineRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "PlainBend-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim sample = Path.Combine(folder, "nuga.dxf")
            Sheet().Save(sample)
            Try
                FlatBlank.Load(sample)
                Throw New Exception("Joonisleht ei tohi minna lahtilaotuse failiks.")
            Catch ex As InvalidDataException When ex.Message.Contains("joonisleht")
            End Try
            Dim read = DrawingSheetBends.Read(sample)
            If read.Blank Is Nothing OrElse read.Marks.Count <> 1 Then Throw New Exception("Märgeteta paindejoont ei leitud: " & String.Join(" / ", read.Notes))
            Dim mark = read.Marks(0)
            If Math.Abs(mark.Angle - 40) > 0.11 OrElse Not Double.IsNaN(mark.Radius) OrElse Math.Abs(mark.Length - 60) > 0.05 Then
                Throw New Exception("Paine 40°, raadiuseta, pikkus 60; saadi " & mark.Angle & "° R" & mark.Radius & " L" & mark.Length)
            End If
            If Math.Abs(mark.X1 - 420) > 0.05 OrElse Math.Abs(mark.X2 - 420) > 0.05 Then Throw New Exception("Paindejoon x = 420, saadi " & mark.X1)
            If Math.Abs(read.Blank.BoxLength - 200) > 0.1 OrElse Math.Abs(read.Blank.BoxWidth - 60) > 0.1 OrElse read.Blank.Holes.Count <> 1 Then
                Throw New Exception("Laotus 200 × 60 ühe avaga, saadi " & read.Blank.Describe())
            End If
            If Math.Abs(read.Facts.Thickness - 4) > 0.001 Then Throw New Exception("Paksus 4 tükireast PL.4x60x200, saadi " & read.Facts.Thickness)
            Dim stepFile = Path.Combine(folder, "nuga.step")
            If BentSolidStep.Write(stepFile, "nuga", read.Blank.Contour, read.Blank.Holes, read.Marks, 4, Nothing, read.Blank.Cutouts) <= 0 Then
                Throw New Exception("Painutatud tahkis peab tekkima.")
            End If
            ' Lõikefail, kus sama detail on neli korda kõrvuti (18.12.2026), ei ole joonisleht: loetakse üks detail.
            Dim nest As New DxfDocument()
            For copy = 0 To 3
                Dim ox = copy * 130.0
                Dim pts = {New Vector2(ox, 0), New Vector2(ox + 90, 0), New Vector2(ox + 100, 10), New Vector2(ox + 100, 50), New Vector2(ox + 90, 60),
                           New Vector2(ox + 10, 60), New Vector2(ox, 50), New Vector2(ox, 10)}
                For i = 0 To pts.Length - 1
                    nest.Entities.Add(New Line(pts(i), pts((i + 1) Mod pts.Length)))
                Next
            Next
            Dim nestFile = Path.Combine(folder, "neli.dxf")
            nest.Save(nestFile)
            Dim one = FlatBlank.Load(nestFile)
            If Math.Abs(one.BoxLength - 100) > 0.01 OrElse Math.Abs(one.BoxWidth - 60) > 0.01 OrElse one.Cutouts.Count <> 0 Then
                Throw New Exception("Nelja ühesuguse detailiga lõikefail: üks detail 100 × 60, saadi " & one.Describe())
            End If
            If Math.Abs(DrawingFacts.FromText("Dimensions, standard Plate 1-467x467 Material S355").Thickness - 1) > 0.001 Then
                Throw New Exception("Paksus Inventori lahtrist Plate 1-467x467 peab olema 1.")
            End If
            Console.WriteLine("PASS: nelja ühesuguse detailiga lõikefail loetakse lahtilaotuseks; paksus lahtrist Plate 1-467x467.")
            ' 1.20.0 (kasutaja 23.12.2026, käsitsi tehtud laotus õppimiseks): laotuse eksport, kus paindejooned on omaette kihil
            ' (Bend Lines Up / Bend Lines Down) ja nurk on joone kõrval tekstina. Paindejoon ei tohi kontuuri tükeldada.
            Dim layeredFile = Path.Combine(folder, "kihid.dxf")
            LayeredFlat().Save(layeredFile)
            Dim plainBlank = FlatBlank.Load(layeredFile)
            If Math.Abs(plainBlank.BoxLength - 200) > 0.01 OrElse Math.Abs(plainBlank.BoxWidth - 140) > 0.01 Then
                Throw New Exception("Paindekihiga laotus: kontuur 200 × 140 (paindejooned ei ole kontuur), saadi " & plainBlank.Describe())
            End If
            If Not DrawingSheetBends.HasBendLayers(plainBlank.Document) Then Throw New Exception("Paindejoonte kiht peab olema ära tuntud.")
            If DrawingSheetBends.HasBendLayers(nest) Then Throw New Exception("Kihita lõikefailis ei ole paindejoonte kihti.")
            Dim layered = DrawingSheetBends.Read(layeredFile)
            If layered.Blank Is Nothing OrElse layered.Marks.Count <> 4 Then Throw New Exception("Paindekihiga laotus: 4 painet, saadi " & String.Join(" / ", layered.Notes))
            If layered.Marks.Where(Function(m) m.Up).Count() <> 2 OrElse layered.Marks.Where(Function(m) Not m.Up).Count() <> 2 Then
                Throw New Exception("Suund kihi nimest: 2 üles (Bend Lines Up) ja 2 alla (Bend Lines Down).")
            End If
            If layered.Marks.Any(Function(m) Math.Abs(m.Angle - 90) > 0.001 OrElse Not Double.IsNaN(m.Radius)) Then
                Throw New Exception("Nurk 90° joone kõrval olevast tekstist (ja ühine nurk, kui kõrval teksti ei ole), raadiust failis ei ole.")
            End If
            Dim layeredLengths = layered.Marks.Select(Function(m) Math.Round(m.Length, 1)).OrderBy(Function(v) v).ToList()
            If Not layeredLengths.SequenceEqual({100.0, 100.0, 160.0, 160.0}) Then
                Throw New Exception("Paindejoonte pikkused 100, 100, 160, 160; saadi " & String.Join(", ", layeredLengths))
            End If
            If Math.Abs(layered.Blank.BoxLength - 200) > 0.01 OrElse Not layered.Notes.Any(Function(n) n.StartsWith("Paindejoonte kiht", StringComparison.Ordinal)) Then
                Throw New Exception("Paindekihiga laotus 200 × 140 ja märkus kihi kohta; saadi " & String.Join(" / ", layered.Notes))
            End If
            Console.WriteLine("PASS: laotuse eksport paindejoonte kihiga (Bend Lines Up / Down): kontuur ilma paindejoonteta, 4 painet suuna ja nurgaga, raadiuseta.")
            Console.WriteLine("PASS: märgeteta paindejoon joonislehel: lahtilaotuse vaade sildi järgi (0,08 vahega kontuur), nurk 40° külgvaatest, paksus tükireast; joonisleht ei lähe lahtilaotuse failiks.")
        Finally
            Try
                Directory.Delete(folder, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub

    ''' <summary>Kandiku laotus nagu CAD-i lehtmetalli eksport: kontuur kihil 0, paindejooned kihtidel Bend Lines Up / Down,
    ''' nurgatekstid kihil Bend Dimensions (ühe joone kõrval teksti ei ole), mõõdujoon kihil Dimension.</summary>
    Private Function LayeredFlat() As DxfDocument
        Dim doc As New DxfDocument()
        Dim pts = {New Vector2(20, 0), New Vector2(180, 0), New Vector2(180, 20), New Vector2(200, 20), New Vector2(200, 120), New Vector2(180, 120),
                   New Vector2(180, 140), New Vector2(20, 140), New Vector2(20, 120), New Vector2(0, 120), New Vector2(0, 20), New Vector2(20, 20)}
        For i = 0 To pts.Length - 1
            doc.Entities.Add(New Line(pts(i), pts((i + 1) Mod pts.Length)))
        Next
        Dim upLayer As New netDxf.Tables.Layer("Bend Lines Up")
        Dim downLayer As New netDxf.Tables.Layer("Bend Lines Down")
        Dim textLayer As New netDxf.Tables.Layer("Bend Dimensions")
        Dim dimensionLayer As New netDxf.Tables.Layer("Dimension")
        doc.Entities.Add(New Line(New Vector2(180, 20), New Vector2(20, 20)) With {.Layer = upLayer})
        doc.Entities.Add(New Line(New Vector2(20, 120), New Vector2(180, 120)) With {.Layer = upLayer})
        doc.Entities.Add(New Line(New Vector2(20, 20), New Vector2(20, 120)) With {.Layer = downLayer})
        doc.Entities.Add(New Line(New Vector2(180, 120), New Vector2(180, 20)) With {.Layer = downLayer})
        doc.Entities.Add(New MText("90°", New Vector2(100, 18.3), 2.5) With {.Layer = textLayer})
        doc.Entities.Add(New MText("90°", New Vector2(100, 121.7), 2.5) With {.Layer = textLayer})
        doc.Entities.Add(New MText("90°", New Vector2(21.7, 70), 2.5) With {.Layer = textLayer})
        doc.Entities.Add(New Line(New Vector2(0, -12), New Vector2(200, -12)) With {.Layer = dimensionLayer})
        Return doc
    End Function

    Private Function Sheet() As DxfDocument
        Dim document As New DxfDocument()
        Dim line = Sub(x1 As Double, y1 As Double, x2 As Double, y2 As Double) document.Entities.Add(New Line(New Vector2(x1, y1), New Vector2(x2, y2)))
        ' Lahtilaotuse vaade 200 × 60, vasakus alumises nurgas 0,08 vahe, paindejoon x = 420, ava Ø10.
        line(300.08, 100, 500, 100) : line(500, 100, 500, 160) : line(500, 160, 300, 160) : line(300, 160, 300, 100)
        line(420, 100, 420, 160)
        document.Entities.Add(New Circle(New Vector2(340, 130), 5))
        document.Entities.Add(New Text("Detail in unfolded position", New Vector2(350, 80), 3.5))
        ' Külgvaade: t 4, sirge osa 120, siis 40° üles 80; mõlemad servad murduvad samas kohas (teravnurk).
        Dim c = Math.Cos(40 * Math.PI / 180), s = Math.Sin(40 * Math.PI / 180)
        Dim u = 4 * (1 - c) / s
        Dim kx = 120 - 4 * s + u * c
        Dim ex = 120 + 80 * c, ey = 300 + 80 * s
        line(0, 300, 120, 300) : line(120, 300, ex, ey)
        line(0, 304, kx, 304) : line(kx, 304, ex - 4 * s, ey + 4 * c)
        line(0, 300, 0, 304) : line(ex, ey, ex - 4 * s, ey + 4 * c)
        ' Nurgatempel: ruudustik ja tükirida.
        For i = 0 To 9
            line(600, i * 6, 800, i * 6)
        Next
        For i = 0 To 11
            line(600 + i * 18, 0, 600 + i * 18, 54)
        Next
        document.Entities.Add(New Text("PL.4x60x200", New Vector2(610, 2), 2.5))
        document.Entities.Add(New Text("S355J2", New Vector2(700, 2), 2.5))
        Return document
    End Function
End Module