Imports System.Globalization
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports DxfSorter.Bending
Imports DxfSorter.Import
Imports DxfSorter.StepImport

' Pildi ja PDF-i import (1.6.0, DxfSorter.Import): rasterjoonis (jooned) → plaat aukudega, täidetud kujund → ring augu ja mõõtkavaga,
' vektor-PDF → polüjooned, ring, katkendjoon, täidetud riba jooneks, tekst; skaneeritud PDF → raster mm/piksliga lehe järgi;
' salvestatud DXF avaneb eraldajas sildita režiimis.
Friend Module GeometrySourceRegression
    Private folder As String

    Public Sub Run()
        folder = Path.Combine(Path.GetTempPath(), "Import-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            OutlineDrawing()
            FilledShape()
            PngReader()
            VectorPdf()
            MeasuredProductionPdf()
            ScannedPdf()
            BendPdf()
            PairedTrayPdf()
            Console.WriteLine("PASS: pildi ja PDF-i import — joonis joontena (plaat, ringauk, nelinurkauk, kriips ja tekst välja), täidetud kujund (ring, mõõtkava laiuse järgi), PNG lugeja, vektor-PDF (ristkülik, ring, katkendjoon, täidetud riba, tekst, mõõtkava), skaneeritud PDF, DXF eraldajas sildita režiimis.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    Private Sub WritePairedTraySamples(outputFolder As String)
        Dim pdf = Path.Combine(outputFolder, "paired-tray.pdf")
        Dim flat As New StringBuilder
        Dim scale = 72 / 25.4 / 4
        Dim point = Function(x As Double, y As Double) $"{(200 + x * scale).ToString("0.#####", CultureInfo.InvariantCulture)} {(400 + y * scale).ToString("0.#####", CultureInfo.InvariantCulture)}"
        flat.AppendLine($"{point(0, 0)} m {point(320, 0)} l {point(320, 280)} l {point(0, 280)} l h S")
        flat.AppendLine($"{point(30, 30)} m {point(30, 250)} l S {point(290, 30)} m {point(290, 250)} l S")
        flat.AppendLine($"{point(30, 30)} m {point(290, 30)} l S {point(30, 250)} m {point(290, 250)} l S")
        For Each y In {35, 245}
            flat.AppendLine($"BT /F1 9 Tf 1 0 0 1 {point(140, y)} Tm (UP 135\260 R2) Tj ET")
        Next
        For Each x In {35, 285}
            flat.AppendLine($"BT /F1 9 Tf 0 1 -1 0 {point(x, 115)} Tm (UP 135\260 R2) Tj ET")
        Next
        flat.AppendLine("BT /F1 9 Tf 90 600 Td (261) Tj ET")
        flat.AppendLine("BT /F1 9 Tf 0 1 -1 0 35 495 Tm (221) Tj ET")
        flat.AppendLine("BT /F1 9 Tf 245 95 Td (Plate 1.5-320x280  Stainless Steel  Scale 1 : 4) Tj ET")
        File.WriteAllBytes(pdf, MakePdf(flat.ToString(), Nothing))

        Dim dxf = Path.Combine(outputFolder, "paired-tray.dxf")
        Dim dia As New netDxf.DxfDocument
        dia.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
        dia.Entities.Add(New netDxf.Entities.Polyline2D({New netDxf.Vector2(0, 0), New netDxf.Vector2(320, 0), New netDxf.Vector2(320, 280), New netDxf.Vector2(0, 280)}, True))
        dia.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector2(80, 10), 3.5))
        dia.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector2(240, 270), 3.5))
        dia.Save(dxf)
    End Sub

    Private Sub PairedTrayPdf()
        WritePairedTraySamples(folder)
        Dim blank = PairedTrayBlank.Load(Path.Combine(folder, "paired-tray.dxf"))
        Dim sheet = PairedBendPdf.Load(Path.Combine(folder, "paired-tray.pdf"), blank.Width, blank.Height)
        Expect(sheet.Thickness = 1.5 AndAlso sheet.Material = "Stainless Steel" AndAlso sheet.X.FinishedWidth = 261 AndAlso sheet.Y.FinishedWidth = 221,
            "PDF-i karbi materjal, paksus ja painutatud gabariidid.")
        Expect(Math.Abs(sheet.X.Marks(0) - 30) < 0.02 AndAlso Math.Abs(sheet.Y.Marks(1) - 250) < 0.02 AndAlso
            sheet.X.Angles.Concat(sheet.Y.Angles).All(Function(angle) angle = 135), "PDF-i püstised ja rõhtsad paindejooned.")

        Dim setup As New BendSetup With {.Thickness = sheet.Thickness, .Machine = PressBrakeMachine.Xpert320Name,
            .Material = BystronicData.LoadEmbedded().Material("1.4301"), .Die = New DieTool With {.OpeningWidth = 12}, .Punch = New PunchTool With {.Radius = 2}}
        Dim calculate = Function(length As Double, axis As PairedBendAxis)
                            Dim legs = PairedTrayBlank.FoldedLengths(length, axis.Marks, axis.FinishedWidth, axis.Angles(0), axis.Radius, sheet.Thickness).
                                Select(Function(value, i) New BendFlange With {.Length = value, .BendAngle = If(i < 2, axis.Angles(i), 90)}).ToList()
                            Return BendCalculator.Calculate(legs, DimensionMode.Outer, setup)
                        End Function
        Dim primary = calculate(blank.Width, sheet.X), cross = calculate(blank.Height, sheet.Y)
        Dim nominalX = PairedTrayBlank.FoldedLengths(blank.Width, sheet.X.Marks, sheet.X.FinishedWidth, 135, 2, sheet.Thickness)
        Dim adjusted = PairedTrayBlank.ToolAdjustedLengths(nominalX, {135.0, 135.0}, 2, {1.8, 1.8})
        Dim tangent = Math.Tan(135 * Math.PI / 360)
        Expect(Math.Abs(adjusted(1) - 2 * (1.8 + sheet.Thickness) * (tangent - 1) - sheet.X.FinishedWidth) < 0.000001 AndAlso
            Math.Abs(adjusted(0) - (1.8 + sheet.Thickness) * tangent - (nominalX(0) - (2 + sheet.Thickness) * tangent)) < 0.000001,
            "Tööriista raadiuse muutmisel säilivad painutatud gabariit ja ääre sirge osa.")
        Dim result = blank.Resize(sheet.X.Marks, sheet.Y.Marks, primary, cross)
        Expect(result.Pattern.BendLines.Count = 4 AndAlso result.Pattern.Holes.Count = 2 AndAlso
            Math.Abs(result.Pattern.Width - primary.FlatLength) < 0.001 AndAlso Math.Abs(result.Pattern.Height - cross.FlatLength) < 0.001,
            "Uus karbi laotus vastab arvutatud PL1 ja PL2 väärtustele.")
        Dim out = DxfSorter.DxfStructureCheck.Load(result.Export(folder, "paired-cut", True))
        Expect(out.Entities.Circles.Count() = 2 AndAlso out.Entities.Circles.All(Function(hole) hole.Radius = 3.5) AndAlso
            out.Entities.Lines.Count(Function(line) line.Layer.Name = "BEND") = 4, "DXF-i ringavade läbimõõdud ja paindejooned säilivad ekspordis.")
    End Sub

    Public Sub WriteBendPdfSamples(outputFolder As String)
        Directory.CreateDirectory(outputFolder)
        Dim f = Function(mm As Double) (mm * 72 / 25.4 / 2).ToString("0.#####", CultureInfo.InvariantCulture)
        Dim point = Function(x As Double, y As Double) f(x) & " " & f(y)
        Dim kappa = 4 * (Math.Sqrt(2) - 1) / 3
        Dim side As New StringBuilder
        Dim tessellated As New StringBuilder
        Dim splitCurves As New StringBuilder
        Dim turn = Math.PI / 4, u = Math.Cos(turn), control = 4 * Math.Tan(turn / 4) / 3
        For Each radius In {2.0, 5.0}
            Dim begin = $"{point(80 + radius, 30)} m {point(80 + radius, 80)} l"
            side.AppendLine(begin)
            tessellated.AppendLine(begin)
            splitCurves.AppendLine(begin)
            side.AppendLine($"{point(80 + radius, 80 + kappa * radius)} {point(80 + kappa * radius, 80 + radius)} {point(80, 80 + radius)} c {point(20, 80 + radius)} l S")
            For sample = 1 To 12
                Dim angle = sample * Math.PI / 24
                tessellated.AppendLine($"{point(80 + radius * Math.Cos(angle), 80 + radius * Math.Sin(angle))} l")
            Next
            tessellated.AppendLine($"{point(20, 80 + radius)} l S")
            splitCurves.AppendLine($"{point(80 + radius, 80 + control * radius)} {point(80 + radius * u * (1 + control), 80 + radius * u * (1 - control))} {point(80 + radius * u, 80 + radius * u)} c")
            splitCurves.AppendLine($"{point(80 + radius * u * (1 - control), 80 + radius * u * (1 + control))} {point(80 + control * radius, 80 + radius)} {point(80, 80 + radius)} c {point(20, 80 + radius)} l S")
        Next
        Dim ends = $"{point(82, 30)} m {point(85, 30)} l S {point(20, 82)} m {point(20, 85)} l S"
        For Each fixture In {(Name:="kulg.pdf", Content:=side), (Name:="kulg-loigud.pdf", Content:=tessellated), (Name:="kulg-kaared.pdf", Content:=splitCurves)}
            File.WriteAllBytes(Path.Combine(outputFolder, fixture.Name), MakePdf(fixture.Content.ToString() & vbLf & ends, Nothing))
        Next

        Dim flat As New StringBuilder
        flat.AppendLine($"{point(20, 20)} m {point(120, 20)} l S {point(120, 80)} m {point(120, 20)} l S")
        flat.AppendLine($"{point(120, 80)} m {point(20, 80)} l S {point(20, 20)} m {point(20, 80)} l S")
        flat.AppendLine($"{point(47, 42)} {f(10)} {f(12)} re S")
        flat.AppendLine($"0 0.8 0 RG {point(80, 20)} m {point(80, 80)} l S")
        File.WriteAllBytes(Path.Combine(outputFolder, "laotus.pdf"), MakePdf(flat.ToString(), Nothing))
        File.WriteAllBytes(Path.Combine(outputFolder, "paindejooned.pdf"), MakePdf($"{point(20, 20)} {f(100)} {f(60)} re S 0 1 0 RG {point(80, 20)} m {point(80, 80)} l S", Nothing))
        File.WriteAllBytes(Path.Combine(outputFolder, "joonteta.pdf"), MakePdf($"{point(20, 20)} {f(100)} {f(60)} re S", Nothing))
        WritePairedTraySamples(outputFolder)
    End Sub

    Private Sub BendPdf()
        Dim fixtures = Path.Combine(folder, "bend")
        WriteBendPdfSamples(fixtures)
        Dim options As New PdfImportOptions With {.BendingGeometry = True, .IncludeTexts = False, .ScaleFactor = 2}

        For Each sample In {"kulg.pdf", "kulg-loigud.pdf", "kulg-kaared.pdf"}
            Dim profileDrawing = PdfImporter.Import(Path.Combine(fixtures, sample), options)
            profileDrawing.MoveToOrigin()
            Dim document = profileDrawing.ToDxf(includeHidden:=False)
            Dim profiles = BendProfileDetector.DetectDrawing(document, requireClosedEnds:=True)
            Expect(profiles.Count = 1, "PDF-i külgvaatest puudub profiil: " & sample)
            Dim profile = profiles.Single()
            Expect(profile.Certain AndAlso profile.InnerRadii.Length = 1 AndAlso Math.Abs(profile.Thickness - 3) < 0.01 AndAlso
                Math.Abs(profile.InnerRadii(0) - 2) < 0.01, "PDF-i külgvaate kaarte peab saama kasutada painde ja paksuse tuvastamiseks: " & sample)
            Expect(Math.Abs(profile.Flanges(0).BendAngle - 90) < 0.05 AndAlso
                Math.Abs(profile.Flanges.Min(Function(flange) flange.Length) - 55) < 0.05 AndAlso
                Math.Abs(profile.Flanges.Max(Function(flange) flange.Length) - 65) < 0.05, "PDF-i külgvaate mõõdud ja mõõtkava: " & sample)
            If sample = "kulg.pdf" Then
                For Each cap In document.Entities.Lines.ToArray()
                    document.Entities.Remove(cap)
                Next
                Expect(Not BendProfileDetector.DetectDrawing(document, requireClosedEnds:=True).Any(Function(p) p.Certain),
                    "Ilma otsajooneta profiil vajab PDF-is vaate käsitsi valimist.")
            End If
        Next

        Dim layout = PdfImporter.Import(Path.Combine(fixtures, "laotus.pdf"), options)
        Dim pattern = BendDrawingLayout.FromDrawing(layout.ToDxf(includeHidden:=False))
        Expect(Math.Abs(pattern.Width - 100) < 0.01 AndAlso Math.Abs(pattern.Height - 60) < 0.01 AndAlso
            pattern.Holes.Count = 1 AndAlso pattern.BendLines.Count = 1, "PDF-laotus säilitab neljast lõigust kontuuri, ava ja rohelise paindejoone.")
        pattern.Thickness = 3
        Dim pathOut = StepFlatExport.Export(pattern, fixtures, "laotus")
        Dim saved = DxfSorter.DxfStructureCheck.Load(pathOut)
        Expect(saved.Entities.Polylines2D.Count() = 2 AndAlso saved.Entities.Lines.Single().Layer.Name = "BEND",
            "PDF-laotuse DXF-is jäävad märgistus ja lõikekontuur eraldi.")

        Dim markedDrawing = PdfImporter.Import(Path.Combine(fixtures, "paindejooned.pdf"), options)
        Dim flat = FlatDxfProfile.FromDrawing(markedDrawing.ToDxf())
        Expect(Math.Abs(flat.BendPositions.Single() - 60) < 0.01, "PDF-i roheline joon tuvastatakse olemasoleva laotuse paindena.")
    End Sub

    ' Lõuend valge, joonistatakse musta: ristkülik joonena, ring joonena, täidetud ketas, kriips.
    Private Class Canvas
        Public ReadOnly W As Integer, H As Integer
        Public ReadOnly P As Byte()
        Public Sub New(w As Integer, h As Integer)
            Me.W = w : Me.H = h
            P = Enumerable.Repeat(CByte(255), w * h).ToArray()
        End Sub
        Public Sub Dot(x As Integer, y As Integer)
            If x >= 0 AndAlso x < W AndAlso y >= 0 AndAlso y < H Then P(y * W + x) = 0
        End Sub
        Public Sub Rect(x0 As Integer, y0 As Integer, x1 As Integer, y1 As Integer, width As Integer)
            For t = 0 To width - 1
                For x = x0 To x1 : Dot(x, y0 + t) : Dot(x, y1 - t) : Next
                For y = y0 To y1 : Dot(x0 + t, y) : Dot(x1 - t, y) : Next
            Next
        End Sub
        Public Sub FillRect(x0 As Integer, y0 As Integer, x1 As Integer, y1 As Integer)
            For y = y0 To y1 : For x = x0 To x1 : Dot(x, y) : Next : Next
        End Sub
        Public Sub Ring(cx As Double, cy As Double, r As Double, width As Double)
            For y = 0 To H - 1
                For x = 0 To W - 1
                    Dim d = Math.Sqrt((x + 0.5 - cx) ^ 2 + (y + 0.5 - cy) ^ 2)
                    If d >= r - width / 2 AndAlso d <= r + width / 2 Then Dot(x, y)
                Next
            Next
        End Sub
        Public Sub Disk(cx As Double, cy As Double, r As Double, dark As Boolean)
            For y = 0 To H - 1
                For x = 0 To W - 1
                    If (x + 0.5 - cx) ^ 2 + (y + 0.5 - cy) ^ 2 <= r * r Then P(y * W + x) = If(dark, CByte(0), CByte(255))
                Next
            Next
        End Sub
        Public Function Image() As GrayImage
            Return New GrayImage(W, H, P)
        End Function
    End Class

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception(message)
    End Sub

    ' Joonis joontena: plaat 300×200 px (2 px joon), ringauk r=30 ja nelinurkauk 60×40 sees, mõõtjoon ja "tekst" (kriipsud) väljas ja sees.
    Private Sub OutlineDrawing()
        Dim c As New Canvas(400, 300)
        c.Rect(50, 50, 349, 249, 2)
        c.Ring(130, 150, 30, 2)
        c.Rect(220, 130, 279, 169, 2)
        c.FillRect(50, 270, 349, 270)          ' mõõtjoon all
        c.FillRect(300, 80, 330, 81)           ' kriips plaadi sees (tekst)
        c.FillRect(300, 90, 300, 110)
        Dim options As New RasterOptions With {.MillimetresPerPixel = 0.5, .MinHoleAreaMm = 1}
        Dim result = RasterVectorizer.Vectorize(c.Image(), options)
        Expect(result.Polygons.Count = 1, "Joonis joontena: üks detail, leiti " & result.Polygons.Count)
        Dim plate = result.Polygons(0)
        Dim b = (MinX:=plate.Points.Min(Function(p) p.X), MinY:=plate.Points.Min(Function(p) p.Y), MaxX:=plate.Points.Max(Function(p) p.X), MaxY:=plate.Points.Max(Function(p) p.Y))
        Expect(Math.Abs((b.MaxX - b.MinX) - 150) < 1 AndAlso Math.Abs((b.MaxY - b.MinY) - 100) < 1, $"Plaadi mõõt peab olema 150×100 mm: {b.MaxX - b.MinX}×{b.MaxY - b.MinY}")
        Expect(plate.Points.Count = 4, "Ristkülik lihtsustub nelja punktini: " & plate.Points.Count)
        Expect(plate.Holes.Count = 2, "Plaadil peab olema kaks auku (kriips ei ole auk): " & plate.Holes.Count)
        Dim circles = plate.HoleCircles.Where(Function(h) h.HasValue).Select(Function(h) h.Value).ToList()
        Expect(circles.Count = 1, "Üks auk on ring: " & circles.Count)
        Expect(Math.Abs(circles(0).R - 15.5) < 0.8 AndAlso Math.Abs(circles(0).X - 65) < 0.6 AndAlso Math.Abs(circles(0).Y - 75) < 0.6, $"Ringaugu raadius ~15.5 (välisserv) keskpunkt (65,75): r={circles(0).R:0.00} ({circles(0).X:0.0},{circles(0).Y:0.0})")
        Dim rectHole = plate.Holes(plate.HoleCircles.FindIndex(Function(h) Not h.HasValue))
        Expect(rectHole.Count = 4, "Nelinurkauk lihtsustub nelja punktini: " & rectHole.Count)
        Expect(result.Notes.Any(Function(n) n.Contains("kriipsu")), "Teade kriipsude kohta puudub")

        ' DXF → eraldaja: sildita režiim, üks detail kolme objektiga (polüjoon + ring + polüjoon).
        Dim drawing = VectorDrawing.FromRaster(result)
        Expect(drawing.ClosedCount = 3 AndAlso drawing.Circles.Count = 1, "Joonis: 2 polüjoont + ring: " & drawing.Summary())
        Dim dxf = Path.Combine(folder, "plaat_s5_2tk.dxf")
        drawing.SaveDxf(dxf)
        Dim d As New DxfSorter.Drawing(dxf)
        Expect(d.Mode = DxfSorter.DrawingMode.Unlabelled, "Imporditud DXF avaneb sildita režiimis")
        Expect(d.Parts.Count = 1 AndAlso d.Parts(0).EntityCount = 3 AndAlso d.Parts(0).Thickness = "5" AndAlso d.Parts(0).Quantity = 2, "Eraldaja: üks detail 3 objektiga, s5, 2 tk: " & d.Parts.Count & " / " & If(d.Parts.Count > 0, d.Parts(0).EntityCount & " " & d.Parts(0).Thickness & " " & d.Parts(0).Quantity, ""))
        Dim confirm = d.ConfirmPart(d.Parts(0), "plaat", 2, "5")
        Expect(confirm.Success, "Kinnitus: " & confirm.Message)
        Dim out = Path.Combine(folder, "out")
        d.Export(out, "")
        Expect(Directory.GetFiles(out, "*.dxf", SearchOption.AllDirectories).Length = 1, "Eksport peab andma ühe DXF-i")
    End Sub

    ' Täidetud kujund (siluett): must ketas r=100 px valge auguga r=20; mõõtkava laiuse järgi 80 mm.
    Private Sub FilledShape()
        Dim c As New Canvas(300, 300)
        c.Disk(150, 150, 100, True)
        c.Disk(150, 150, 20, False)
        Dim result = RasterVectorizer.Vectorize(c.Image(), New RasterOptions With {.FillOutlines = False, .MillimetresPerPixel = 1})
        Expect(result.Polygons.Count = 1 AndAlso result.Polygons(0).Circle.HasValue AndAlso result.Polygons(0).Holes.Count = 1 AndAlso result.Polygons(0).HoleCircles(0).HasValue, "Täidetud ketas auguga: ring augu-ringiga")
        result.ScaleToWidth(80)
        Dim outer = result.Polygons(0).Circle.Value, hole = result.Polygons(0).HoleCircles(0).Value
        Expect(Math.Abs(outer.R * 2 - 80) < 0.5 AndAlso Math.Abs(hole.R - 8) < 0.5, $"Mõõtkava 80 mm: D={outer.R * 2:0.0}, auk r={hole.R:0.0}")
        ' Sama pilt "joonisena" (FillOutlines=True): ketas on täidetud kujund, auk on ketta sisemine taustaala — tuleb hoiatus/erinevus.
        Dim asOutline = RasterVectorizer.Vectorize(c.Image(), New RasterOptions With {.FillOutlines = True, .MillimetresPerPixel = 1})
        Expect(asOutline.Polygons.Count = 1 AndAlso asOutline.Polygons(0).Circle.HasValue, "Täidetud ketas joonisena: väliskontuur ring")
    End Sub

    ' PNG kirjutaja (zlib, filter 0) + lugeja: hall ja RGB.
    Private Sub PngReader()
        Dim c As New Canvas(40, 30)
        c.FillRect(10, 10, 29, 19)
        Dim png = Path.Combine(folder, "test.png")
        File.WriteAllBytes(png, MakePng(c.W, c.H, c.P, 2, 11.811))
        Dim image = GrayImage.ReadPng(png)
        Expect(image.Width = 40 AndAlso image.Height = 30 AndAlso image.Pixel(0, 0) = 255 AndAlso image.Pixel(15, 15) = 0, "PNG RGB lugeja")
        Expect(Math.Abs(image.Dpi - 300) < 1, "PNG DPI pHYs: " & image.Dpi)
        Dim mm = ImageImporter.MillimetresPerPixelFromDpi(image)
        Expect(mm.HasValue AndAlso Math.Abs(mm.Value - 25.4 / 300) < 1e-6, "mm/piksel DPI-st")
        File.WriteAllBytes(png, MakePng(c.W, c.H, c.P, 0, 0))
        Dim gray = GrayImage.ReadPng(png)
        Expect(gray.Pixel(15, 15) = 0 AndAlso gray.Dpi = 0, "PNG hall lugeja")
        Dim drawing = ImageImporter.Import(png, New RasterOptions With {.FillOutlines = False, .MillimetresPerPixel = 1, .MinRegionPixels = 10, .MorphologyRadius = 0})
        Expect(drawing.Polylines.Count = 1 AndAlso drawing.Polylines(0).Closed AndAlso drawing.Polylines(0).Points.Count = 4, "PNG → üks suletud nelinurk: " & drawing.Summary())
        Dim palette As Byte() = {0, 0, 0, 0, 0, 0, 0, 0, 0}
        Dim indexed = GrayImage.ReadPng(MakePng(3, 1, {CByte(0), CByte(1), CByte(2)}, 3, 0, palette, {CByte(0), CByte(128)}))
        Expect(indexed.Pixels.SequenceEqual({CByte(255), CByte(127), CByte(0)}), "PNG paleti läbipaistvus peab segunema valge taustaga")
        Dim transparentGray = GrayImage.ReadPng(MakePng(2, 1, {CByte(0), CByte(24)}, 0, 0, transparency:={CByte(0), CByte(0)}))
        Expect(transparentGray.Pixels.SequenceEqual({CByte(255), CByte(24)}), "PNG läbipaistev halltoon")
        Dim transparentRgb = GrayImage.ReadPng(MakePng(2, 1, {CByte(0), CByte(24)}, 2, 0, transparency:=New Byte(5) {}))
        Expect(transparentRgb.Pixels.SequenceEqual({CByte(255), CByte(24)}), "PNG läbipaistev RGB värv")
    End Sub

    ' Vektor-PDF: ristkülik 100×50 mm (tee), ring R=10 (4 Bezier'i), katkendjoon, täidetud riba 80×0.3 mm, tekst "ABC"; mõõtkava 1:2.
    Private Sub VectorPdf()
        Dim pt = 72 / 25.4
        Dim f = Function(v As Double) (v * pt).ToString("0.###", CultureInfo.InvariantCulture)
        Dim kappa = 0.5523
        Dim content As New StringBuilder
        content.AppendLine("0.2 w")
        content.AppendLine($"{f(20)} {f(20)} {f(100)} {f(50)} re S")
        content.AppendLine($"{f(50 + 10)} {f(40)} m")
        content.AppendLine($"{f(60)} {f(40 + 10 * kappa)} {f(50 + 10 * kappa)} {f(50)} {f(50)} {f(50)} c")
        content.AppendLine($"{f(50 - 10 * kappa)} {f(50)} {f(40)} {f(40 + 10 * kappa)} {f(40)} {f(40)} c")
        content.AppendLine($"{f(40)} {f(40 - 10 * kappa)} {f(50 - 10 * kappa)} {f(30)} {f(50)} {f(30)} c")
        content.AppendLine($"{f(50 + 10 * kappa)} {f(30)} {f(60)} {f(40 - 10 * kappa)} {f(60)} {f(40)} c h S")
        content.AppendLine($"[3 2] 0 d {f(20)} {f(90)} m {f(120)} {f(90)} l S [] 0 d")
        content.AppendLine($"{f(20)} {f(100)} {f(80)} {f(0.3)} re f")
        content.AppendLine($"BT /F1 12 Tf {f(20)} {f(110)} Td (ABC) Tj ET")
        Dim pdf = Path.Combine(folder, "joonis_s3.pdf")
        File.WriteAllBytes(pdf, MakePdf(content.ToString(), Nothing))
        Expect(PdfImporter.PageCount(pdf) = 1, "PDF lehti 1")
        Dim drawing = PdfImporter.Import(pdf, New PdfImportOptions With {.ScaleFactor = 2})
        Dim closed = drawing.Polylines.Where(Function(p) p.Closed).ToList()
        Expect(closed.Count = 1 AndAlso closed(0).Points.Count = 4, "PDF ristkülik: " & drawing.Summary())
        Dim w = closed(0).Points.Max(Function(p) p.X) - closed(0).Points.Min(Function(p) p.X)
        Expect(Math.Abs(w - 200) < 0.05, "Ristküliku laius 1:2 → 200 mm: " & w.ToString("0.00", CultureInfo.InvariantCulture))
        Expect(drawing.Circles.Count = 1 AndAlso Math.Abs(drawing.Circles(0).R - 20) < 0.1, "PDF ring R=20: " & If(drawing.Circles.Count > 0, drawing.Circles(0).R.ToString("0.00", CultureInfo.InvariantCulture), "-"))
        Expect(drawing.Lines.Count = 2, "Katkendjoon ja riba → 2 joont: " & drawing.Lines.Count)
        Expect(drawing.Lines.Any(Function(l) l.Layer = VectorDrawing.HiddenLayer), "Katkendjoon kihile Peitjooned")
        Dim strip = drawing.Lines.First(Function(l) l.Layer = VectorDrawing.CutLayer)
        Expect(Math.Abs(strip.Y1 - strip.Y2) < 0.01 AndAlso Math.Abs(Math.Abs(strip.X2 - strip.X1) - 160) < 0.05, "Täidetud riba keskjoon 160 mm")
        Expect(drawing.Texts.Count = 1 AndAlso drawing.Texts(0).Value = "ABC", "PDF tekst ABC: " & drawing.Texts.Count)
        Dim dxf = Path.Combine(folder, "joonis_s3.dxf")
        drawing.SaveDxf(dxf)
        Dim d As New DxfSorter.Drawing(dxf)
        Expect(d.Mode = DxfSorter.DrawingMode.Unlabelled AndAlso d.Parts.Count = 1 AndAlso d.Parts(0).EntityCount = 2 AndAlso d.Parts(0).Thickness = "3", "PDF DXF eraldajas: plaat ringauguga, s3: " & d.Parts.Count)
    End Sub

    Private Sub MeasuredProductionPdf()
        Dim content As String() = {
            "0 0 0 RG 100 275 155.9055 85.0394 re S 100 407 155.9055 5.6693 re S",
            "0 0 1 RG 100 261 m 255.9055 261 l S 269 275 m 269 360.0394 l S",
            "BT /F1 8 Tf 170 266 Td (110) Tj ET",
            "BT /F1 8 Tf 0 1 -1 0 275 313 Tm (60) Tj ET"}
        Dim title As String() = {
            "BT /F1 8 Tf 310 140 Td (Thickness) Tj ET",
            "BT /F1 8 Tf 370 140 Td (Material) Tj ET",
            "BT /F1 8 Tf 340 126 Td (Test.psm) Tj ET",
            "BT /F1 8 Tf 310 112 Td (4 mm) Tj ET",
            "BT /F1 8 Tf 370 112 Td (S235JR) Tj ET"}
        Dim path = System.IO.Path.Combine(folder, "moodistatud-plaat.pdf")
        File.WriteAllBytes(path, MakePdf(String.Join(vbLf, title.Concat(content)), Nothing))
        Dim facts As New DrawingFacts
        Dim result = ProductionPdf.Read(path, facts)
        Expect(result IsNot Nothing AndAlso result.Marks.Count = 0, "Mõõdistatud PDF: põhivaade ja paksust kinnitav kõrvalvaade")
        Expect(Math.Abs(result.Blank.BoxLength - 110) < 0.02 AndAlso Math.Abs(result.Blank.BoxWidth - 60) < 0.02, "PDF-i mõõdud tuleb võtta mõõtjoontelt")
        Expect(facts.MaterialToken = "S235JR" AndAlso facts.Thickness = 4, "PDF-i nurgatempli materjal ja paksus")
        Dim stepPath = System.IO.Path.Combine(folder, "moodistatud-plaat.step")
        Dim faces = BentSolidStep.Write(stepPath, "plaat", result.Blank.Contour, result.Blank.Holes, result.Marks, result.Thickness)
        Expect(faces = 6 AndAlso File.Exists(stepPath), "Paindeta plaadi STEP peab olema suletud tahkis")

        File.WriteAllBytes(path, MakePdf(String.Join(vbLf, title.Concat(content.Skip(1).Prepend("0 0 0 RG 100 275 155.9055 85.0394 re S"))), Nothing))
        Expect(ProductionPdf.Read(path, facts) Is Nothing, "Üksik ristkülik ilma paksust kinnitava vaateta ei ole tõend plaadi kohta")
    End Sub

    ' Skaneeritud PDF: 200×100 px hall pilt (must raam 2 px, sees valge) lehel 100×50 mm → plaat 100×50 mm.
    Private Sub ScannedPdf()
        Dim c As New Canvas(200, 100)
        c.Rect(0, 0, 199, 99, 2)
        Dim pt = 72 / 25.4
        Dim image = (Width:=200, Height:=100, Data:=Zlib(c.P))
        Dim content = $"q {(100 * pt).ToString("0.###", CultureInfo.InvariantCulture)} 0 0 {(50 * pt).ToString("0.###", CultureInfo.InvariantCulture)} {(10 * pt).ToString("0.###", CultureInfo.InvariantCulture)} {(10 * pt).ToString("0.###", CultureInfo.InvariantCulture)} cm /Im1 Do Q"
        Dim pdf = Path.Combine(folder, "skann.pdf")
        File.WriteAllBytes(pdf, MakePdf(content & vbLf & "BT /F1 12 Tf 25 25 Td (OCR) Tj ET", image))
        Dim drawing = PdfImporter.Import(pdf, New PdfImportOptions())
        Expect(drawing.Notes.Any(Function(n) n.StartsWith("Skaneeritud")), "Skaneeritud PDF tee: " & String.Join(" | ", drawing.Notes))
        Expect(drawing.Polylines.Count = 1 AndAlso drawing.Polylines(0).Closed, "Skann → üks suletud kontuur: " & drawing.Summary())
        Expect(drawing.Texts.Count = 1 AndAlso drawing.Texts(0).Value = "OCR", "Skaneeritud PDF-i tekstikiht peab säilima")
        Expect(PdfImporter.Import(pdf, New PdfImportOptions With {.IncludeTexts = False}).Texts.Count = 0, "Skanni teksti valikut peab järgima")
        Dim b = drawing.Bounds().Value
        Expect(Math.Abs((b.MaxX - b.MinX) - 100) < 1 AndAlso Math.Abs((b.MaxY - b.MinY) - 50) < 1 AndAlso Math.Abs(b.MinX - 10) < 1, $"Skanni mõõt lehe järgi 100×50 mm alates (10,10): {b.MaxX - b.MinX:0.0}×{b.MaxY - b.MinY:0.0} @ {b.MinX:0.0}")
    End Sub

    ' ---- abivahendid: zlib, PNG, PDF ----

    Private Function Zlib(data As Byte()) As Byte()
        Using output As New MemoryStream
            Using z As New ZLibStream(output, CompressionLevel.Optimal, True)
                z.Write(data, 0, data.Length)
            End Using
            Return output.ToArray()
        End Using
    End Function

    Private Function MakePng(w As Integer, h As Integer, gray As Byte(), colorType As Integer, pixelsPerMm As Double, Optional palette As Byte() = Nothing, Optional transparency As Byte() = Nothing) As Byte()
        Dim channels = If(colorType = 2, 3, 1)
        Dim raw As New List(Of Byte)
        For y = 0 To h - 1
            raw.Add(0)
            For x = 0 To w - 1
                For ch = 1 To channels : raw.Add(gray(y * w + x)) : Next
            Next
        Next
        Dim result As New MemoryStream
        result.Write({&H89, &H50, &H4E, &H47, &HD, &HA, &H1A, &HA}, 0, 8)
        Dim ihdr As New List(Of Byte)
        ihdr.AddRange(Big(w)) : ihdr.AddRange(Big(h)) : ihdr.AddRange({8, CByte(colorType), 0, 0, 0})
        Chunk(result, "IHDR", ihdr.ToArray())
        If pixelsPerMm > 0 Then
            Dim ppm = CInt(Math.Round(pixelsPerMm * 1000))
            Dim phys As New List(Of Byte)
            phys.AddRange(Big(ppm)) : phys.AddRange(Big(ppm)) : phys.Add(1)
            Chunk(result, "pHYs", phys.ToArray())
        End If
        If palette IsNot Nothing Then Chunk(result, "PLTE", palette)
        If transparency IsNot Nothing Then Chunk(result, "tRNS", transparency)
        Chunk(result, "IDAT", Zlib(raw.ToArray()))
        Chunk(result, "IEND", New Byte() {})
        Return result.ToArray()
    End Function

    Private Function Big(v As Integer) As Byte()
        Return {CByte((v >> 24) And 255), CByte((v >> 16) And 255), CByte((v >> 8) And 255), CByte(v And 255)}
    End Function

    Private Sub Chunk(stream As Stream, kind As String, body As Byte())
        stream.Write(Big(body.Length), 0, 4)
        Dim typeBytes = Encoding.ASCII.GetBytes(kind)
        stream.Write(typeBytes, 0, 4)
        stream.Write(body, 0, body.Length)
        Dim crc = Crc32(typeBytes.Concat(body).ToArray())
        stream.Write(Big(CInt(crc And &H7FFFFFFF) Or If((crc And &H80000000UI) <> 0, Integer.MinValue, 0)), 0, 4)
    End Sub

    Private Function Crc32(data As Byte()) As UInteger
        Dim crc = &HFFFFFFFFUI
        For Each b In data
            crc = crc Xor b
            For k = 0 To 7
                crc = If((crc And 1) <> 0, (crc >> 1) Xor &HEDB88320UI, crc >> 1)
            Next
        Next
        Return crc Xor &HFFFFFFFFUI
    End Function

    ' Sünteetiline nurgatempliga PDF (ainult tekst, Helvetica), nt materjali tuvastuse kontrolliks.
    Public Sub WriteTextPdf(fileName As String, text As String)
        Dim escaped = text.Replace("\", "\\").Replace("(", "\(").Replace(")", "\)")
        File.WriteAllBytes(fileName, MakePdf("BT /F1 10 Tf 400 60 Td (" & escaped & ") Tj ET", Nothing))
    End Sub

    ' Minimaalne PDF: A4 leht, sisuvoog ja (valikuline) hall 8-bitine Flate-pilt /Im1.
    Private Function MakePdf(content As String, image As (Width As Integer, Height As Integer, Data As Byte())?) As Byte()
        Dim objects As New List(Of Byte())
        Dim ascii = Function(s As String) Encoding.ASCII.GetBytes(s)
        objects.Add(ascii("<< /Type /Catalog /Pages 2 0 R >>"))
        objects.Add(ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"))
        Dim resources = "/Font << /F1 5 0 R >>" & If(image.HasValue, " /XObject << /Im1 6 0 R >>", "")
        objects.Add(ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595.276 841.89] /Contents 4 0 R /Resources << " & resources & " >> >>"))
        Dim contentBytes = ascii(content)
        objects.Add(ascii("<< /Length " & contentBytes.Length & " >>" & vbLf & "stream" & vbLf).Concat(contentBytes).Concat(ascii(vbLf & "endstream")).ToArray())
        objects.Add(ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"))
        If image.HasValue Then
            objects.Add(ascii($"<< /Type /XObject /Subtype /Image /Width {image.Value.Width} /Height {image.Value.Height} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode /Length {image.Value.Data.Length} >>" & vbLf & "stream" & vbLf).Concat(image.Value.Data).Concat(ascii(vbLf & "endstream")).ToArray())
        End If
        Dim output As New MemoryStream
        Dim write = Sub(b As Byte()) output.Write(b, 0, b.Length)
        write(ascii("%PDF-1.4" & vbLf))
        Dim offsets As New List(Of Long)
        For i = 0 To objects.Count - 1
            offsets.Add(output.Position)
            write(ascii((i + 1) & " 0 obj" & vbLf))
            write(objects(i))
            write(ascii(vbLf & "endobj" & vbLf))
        Next
        Dim xref = output.Position
        write(ascii("xref" & vbLf & "0 " & (objects.Count + 1) & vbLf & "0000000000 65535 f " & vbLf))
        For Each o In offsets
            write(ascii(o.ToString("0000000000", CultureInfo.InvariantCulture) & " 00000 n " & vbLf))
        Next
        write(ascii("trailer" & vbLf & "<< /Size " & (objects.Count + 1) & " /Root 1 0 R >>" & vbLf & "startxref" & vbLf & xref & vbLf & "%%EOF" & vbLf))
        Return output.ToArray()
    End Function
End Module
