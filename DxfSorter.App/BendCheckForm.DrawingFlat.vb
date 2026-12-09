Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.Import

' "Tee pinnalaotus": PDF + sama nimega DXF/DWG korraga. PDF annab paksuse, materjali, paindejooned ja nende nurgad (DOWN/UP 89° R 12),
' DXF/DWG annab täpse kontuuri (paindejoone pikkus lõigatakse kontuuriga). Tulemuseks on iga painde kontroll ilma simulatsioonita:
' mahaarvamine, jõud, pingi ja tööriistade piirid. Töötab ka ainult PDF-iga (pikkus on siis PDF-i paindejoone pikkus) ja ainult
' DXF-iga (siis märkmeid ei ole ja jääb lahtilaotuse mõõt, avad ning materjal/paksus joonise tekstist).
Partial Friend Class BendCheckForm

    Private ReadOnly flatDrawingButton As New Button With {.Text = "Tee pinnalaotus…", .AutoSize = True}
    Private lastFlatMarks As List(Of DrawingBendMark)
    Private lastFlatThickness As Double
    ' Laotus, millest painded tehti (loadedBlank kaob, kui Painutus läheb STEP-režiimi) ja painutatud detaili 3D-vaade STEP-režiimis.
    Private lastFlatBlank As FlatBlank
    Private bentPreview As List(Of MeshQuad)

    Private Sub OpenFlatDrawing()
        Dim fileName As String
        Using dialog As New OpenFileDialog With {.Title = "Vali pinnalaotuse PDF või DXF/DWG (sama nimega paarilise leiab programm ise)",
                                                 .Filter = "Joonis (PDF, DXF, DWG)|*.pdf;*.dxf;*.dwg|PDF|*.pdf|DXF/DWG|*.dxf;*.dwg"}
            If lastFolder IsNot Nothing Then dialog.InitialDirectory = lastFolder
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            fileName = dialog.FileName
        End Using
        lastFolder = Path.GetDirectoryName(fileName)
        Try
            RunFlatDrawing(fileName)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Pinnalaotuse lugemine", ex, fileName)
        End Try
    End Sub

    ''' <summary>Tavalisest avamisest ("Ava joonis…"): kui PDF-is (või DXF/DWG kõrval olevas sama nimega PDF-is) on paindemärked
    ''' DOWN/UP nurk R, tehakse pinnalaotus ja painete kontroll automaatselt. False = märkeid ei ole, avamine jätkub vanaviisi.</summary>
    Private Function TryAutoFlatDrawing(fileName As String) As Boolean
        ' Uus fail: eelmise pinnalaotuse 3D-vaade ei kehti enam (ka STEP-i puhul).
        bentPreview = Nothing
        Dim extension = Path.GetExtension(fileName).ToLowerInvariant()
        If extension <> ".pdf" AndAlso extension <> ".dxf" AndAlso extension <> ".dwg" Then Return False
        Dim pdf = If(extension = ".pdf", fileName, DrawingMaterial.CompanionPdf(fileName))
        If pdf Is Nothing Then Return False
        Dim found As PdfBendMarks
        Try
            found = PdfBendMarks.Read(pdf)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Pinnalaotus: PDF-i paindemärkeid ei saanud lugeda", ex.Message, pdf)
            Return False
        End Try
        If Not found.Marks.Any(Function(m) Not Double.IsNaN(m.Angle)) Then
            Diagnostics.EventInfo("Pinnalaotus: PDF-is ei ole DOWN/UP paindemärkeid, avan vanaviisi", String.Join(" ", found.Notes), pdf)
            Return False
        End If
        lastFolder = Path.GetDirectoryName(fileName)
        RunFlatDrawing(fileName)
        Return True
    End Function

    Private Shared Function CompanionCad(pdf As String) As String
        For Each extension In {".dxf", ".dwg"}
            Dim candidate = Path.ChangeExtension(pdf, extension)
            If File.Exists(candidate) Then Return candidate
        Next
        Return Nothing
    End Function

    Private Sub RunFlatDrawing(fileName As String)
        bentPreview = Nothing
        lastFlatBlank = Nothing
        lastFlatMarks = Nothing
        Dim isPdf = Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
        Dim pdf = If(isPdf, fileName, DrawingMaterial.CompanionPdf(fileName))
        ' Sama nimega DXF eelistatakse (DWG on sageli joonisleht); kui kõrval CAD-faili ei ole, kasutatakse valitud faili.
        Dim cad = If(pdf Is Nothing, Nothing, CompanionCad(pdf))
        If cad Is Nothing AndAlso Not isPdf Then cad = fileName
        Dim notes As New List(Of String)
        If pdf Is Nothing Then
            Diagnostics.Warn("Pinnalaotus", "Selle DXF/DWG-i kõrval ei ole sama nimega PDF-i: painete nurki ei saa lugeda. Pane PDF samasse kausta sama nimega.", fileName)
            If cad IsNot Nothing Then TryLoadBlankOnly(cad)
            Return
        End If

        Dim pdfMarks = PdfBendMarks.Read(pdf)
        notes.AddRange(pdfMarks.Notes)
        If pdfMarks.Marks.Count = 0 Then
            Diagnostics.Warn("Pinnalaotus", String.Join(" ", pdfMarks.Notes) & " Ava lahtilaotuse vaatega PDF.", pdf)
            If cad IsNot Nothing Then TryLoadBlankOnly(cad)
            Return
        End If

        Dim facts = DrawingFactsFor(pdf, Nothing)
        Dim scaleMm = If(Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0, facts.DrawingScale, 1.0) * 25.4 / 72

        Dim blank As FlatBlank = Nothing
        If cad IsNot Nothing Then
            Dim problem As String = Nothing
            Try
                blank = FlatBlank.Load(cad)
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException
                problem = ex.Message
            End Try
            If blank Is Nothing Then notes.Add("DXF/DWG-i ei saanud lahtilaotusena lugeda (" & problem & "): kasutan PDF-i mõõte.")
        Else
            notes.Add("Samas kaustas ei ole sama nimega DXF/DWG-i: paindejoone pikkus on PDF-i joone pikkus.")
        End If

        ' PDF → DXF koordinaadid: lahtilaotuse vaate kast PDF-is peab olema sama suur kui DXF-i kontuuri kast.
        Dim mapped = False
        Dim ox = 0.0, oy = 0.0, minPx = 0.0, minPy = 0.0
        If blank IsNot Nothing AndAlso pdfMarks.HasBox Then
            Dim b = ContourBounds(blank)
            Dim boxW = pdfMarks.BoxMaxX - pdfMarks.BoxMinX, boxH = pdfMarks.BoxMaxY - pdfMarks.BoxMinY
            If boxW > 1 AndAlso boxH > 1 AndAlso b.W > 1 AndAlso b.H > 1 Then
                Dim sx = b.W / boxW, sy = b.H / boxH
                If Math.Abs(sx - sy) / sx < 0.02 Then
                    scaleMm = (sx + sy) / 2
                    ox = b.MinX : oy = b.MinY : minPx = pdfMarks.BoxMinX : minPy = pdfMarks.BoxMinY
                    mapped = True
                Else
                    notes.Add("PDF-i lahtilaotuse vaate kuju ei klapi DXF-i kontuuriga (" & Fmt(boxW * scaleMm) & " × " & Fmt(boxH * scaleMm) &
                              " mm vs " & Fmt(b.W) & " × " & Fmt(b.H) & " mm): paindejooni DXF-i ei seotud.")
                End If
            End If
        End If

        If blank IsNot Nothing AndAlso Not mapped Then
            notes.Add("DXF/DWG-i kontuur ei vasta PDF-i lahtilaotuse vaatele (võib olla joonisleht): kasutan ainult PDF-i. Lõike-DXF-i ja 3D mudelit ei tehta.")
            blank = Nothing
        End If

        Dim marks As New List(Of DrawingBendMark)
        For Each m In pdfMarks.Marks.OrderBy(Function(q) Math.Min(q.X1, q.X2)).ThenBy(Function(q) Math.Min(q.Y1, q.Y2))
            Dim mark As New DrawingBendMark With {.Angle = m.Angle, .Up = m.Up, .Radius = m.Radius, .Length = m.Length * scaleMm}
            If mapped Then
                mark.X1 = ox + (m.X1 - minPx) * scaleMm : mark.Y1 = oy + (m.Y1 - minPy) * scaleMm
                mark.X2 = ox + (m.X2 - minPx) * scaleMm : mark.Y2 = oy + (m.Y2 - minPy) * scaleMm
                DrawingBendCheck.ClipToContour(mark, blank.Contour)
            Else
                mark.X1 = m.X1 * scaleMm : mark.Y1 = m.Y1 * scaleMm : mark.X2 = m.X2 * scaleMm : mark.Y2 = m.Y2 * scaleMm
            End If
            marks.Add(mark)
        Next

        ' Materjal, paksus ja tööriistad lähevad vormi sama teed mis lahtilaotuse avamisel.
        If blank IsNot Nothing Then
            LoadBlank(cad, blank)
        Else
            loadedBlank = Nothing
            Dim materialNote = AutoSelectMaterial(pdf, If(facts.Thickness > 0, facts.Thickness, Thickness()))
            If materialNote <> "" Then notes.Add(materialNote)
            If facts.Thickness > 0 AndAlso Math.Abs(facts.Thickness - Thickness()) > 0.001 Then
                Dim material = SelectedMaterial()
                If material IsNot Nothing AndAlso material.Thicknesses().Any(Function(t) Math.Abs(t - facts.Thickness) < 0.001) Then
                    thicknessBox.Text = Fmt(facts.Thickness)
                Else
                    notes.Add("Joonisel on paksus " & Fmt(facts.Thickness) & " mm, aga valitud materjali tabelis seda ei ole.")
                End If
            End If
            Dim radii = marks.Where(Function(m) Not Double.IsNaN(m.Radius)).Select(Function(m) m.Radius).ToList()
            If radii.Count > 0 Then ApplyRadius(Fmt(radii.Min()), 90)
        End If

        Dim setup = CurrentSetupFromInputs()
        If facts.Thickness > 0 AndAlso Math.Abs(facts.Thickness - setup.Thickness) > 0.001 Then
            notes.Add("NB! Joonise paksus " & Fmt(facts.Thickness) & " mm, kontrolli arvutus on paksusega " & Fmt(setup.Thickness) & " mm.")
        End If
        If setup.Material Is Nothing OrElse setup.Die Is Nothing OrElse setup.Punch Is Nothing OrElse Not (setup.Thickness > 0) Then
            Diagnostics.Warn("Pinnalaotus", "Vali materjal, paksus, matriits ja tempel, siis ava pinnalaotus uuesti.", fileName)
            Return
        End If
        Dim result = DrawingBendCheck.Check(marks, setup, verified)
        lastFlatMarks = If(mapped, marks, Nothing)
        lastFlatThickness = setup.Thickness
        lastFlatBlank = If(mapped, blank, Nothing)

        Dim lines As New List(Of String)
        lines.Add("Fail: " & Path.GetFileName(pdf) & If(cad IsNot Nothing, " + " & Path.GetFileName(cad), " (DXF/DWG-i ei ole)"))
        If facts.Any Then lines.Add(facts.Describe())
        If blank IsNot Nothing Then
            lines.Add("Lahtilaotus: " & blank.Describe())
        ElseIf pdfMarks.HasBox Then
            lines.Add("Lahtilaotus PDF-ist: " & Fmt((pdfMarks.BoxMaxX - pdfMarks.BoxMinX) * scaleMm) & " × " & Fmt((pdfMarks.BoxMaxY - pdfMarks.BoxMinY) * scaleMm) & " mm.")
        End If
        lines.Add("Valitud: " & setup.Material.Name & " · t " & Fmt(setup.Thickness) & " mm · " & If(String.IsNullOrWhiteSpace(setup.Machine), "pink valimata", setup.Machine))
        lines.Add(If(Not result.CanBend, "PIIRANG ÜLETATUD", If(result.MachineCheckComplete, "Pingi kontroll läbitud", "Pingi kontroll osaline")) &
                  If(Double.IsNaN(result.MaxTons), "", " · suurim paine ≈ " & Fmt(result.MaxTons) & " t"))
        lines.Add("")
        For Each bend In result.Bends
            lines.Add("Paine " & bend.Index.ToString() & " · " & Fmt(bend.Angle) & "° " & If(bend.Up, "üles", "alla") &
                      " · R" & Fmt(bend.Radius) & " · pikkus " & Fmt(bend.Length) & " mm · mahaarv. " & Fmt(bend.Deduction) & " mm" &
                      If(Double.IsNaN(bend.RequiredTons), "", " · ≈ " & Fmt(bend.RequiredTons) & " t") & " · " & bend.Source)
        Next
        lines.Add("")
        lines.AddRange(result.Problems.Select(Function(p) "✖ " & p))
        lines.AddRange(result.Notes.Concat(notes).Select(Function(n) "⚠ " & n))
        lines.Add("")
        lines.Add("Simulatsiooni ei tehtud. Märge DOWN/UP ja nurk on loetud PDF-ist, kontrolli need joonisega.")

        Diagnostics.EventInfo("Pinnalaotus: painete kontroll", String.Join(Environment.NewLine, lines), fileName)
        ' Painutatud detail Painutuse põhiaknasse (STEP-režiim: PL töökoja mahaarvamistega, tööriistad, 3D ja lahtilaotus).
        If lastFlatMarks IsNot Nothing Then OpenBentInBending()
        ShowFlatDrawingResult(String.Join(Environment.NewLine, lines))
    End Sub

    Private Sub TryLoadBlankOnly(cad As String)
        Dim problem As String = Nothing
        If Not TryLoadBlank(cad, problem) Then Diagnostics.Warn("Pinnalaotus", "DXF/DWG-i ei saanud lahtilaotusena lugeda: " & problem, cad)
    End Sub

    Private Shared Function ContourBounds(blank As FlatBlank) As (MinX As Double, MinY As Double, W As Double, H As Double)
        Dim xs As New List(Of Double), ys As New List(Of Double)
        For Each segment In blank.Contour
            If segment.IsArc Then
                Dim sweep = segment.A1 - segment.A0
                If sweep <= 0 Then sweep += 2 * Math.PI
                For k = 0 To 36
                    xs.Add(segment.CX + segment.R * Math.Cos(segment.A0 + sweep * k / 36))
                    ys.Add(segment.CY + segment.R * Math.Sin(segment.A0 + sweep * k / 36))
                Next
            Else
                xs.Add(segment.X1) : xs.Add(segment.X2) : ys.Add(segment.Y1) : ys.Add(segment.Y2)
            End If
        Next
        If xs.Count = 0 Then Return (0.0, 0.0, 0.0, 0.0)
        Return (xs.Min(), ys.Min(), xs.Max() - xs.Min(), ys.Max() - ys.Min())
    End Function

    Private Sub ShowFlatDrawingResult(report As String)
        Dim window As New Form With {.Text = "Pinnalaotus · painete kontroll", .Width = 980, .Height = 560, .StartPosition = FormStartPosition.CenterParent}
        Dim box As New TextBox With {.Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Both, .WordWrap = False,
                                      .Dock = DockStyle.Fill, .Font = New Font("Consolas", 10), .Text = report}
        window.Controls.Add(box)
        If lastFlatBlank IsNot Nothing OrElse loadedBlank IsNot Nothing Then
            Dim buttons As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .Height = 44, .FlowDirection = FlowDirection.LeftToRight}
            Dim save As New Button With {.Text = "Salvesta lõike-DXF (laserile)", .AutoSize = True}
            AddHandler save.Click, Sub() ExportFlatCut()
            buttons.Controls.Add(save)
            If lastFlatMarks IsNot Nothing Then
                Dim model As New Button With {.Text = "Salvesta 3D mudel (STEP, STL, DXF)", .AutoSize = True}
                AddHandler model.Click, Sub() ExportBentModel()
                buttons.Controls.Add(model)
                Dim openBent As New Button With {.Text = "Ava uuesti Painutuses (3D, PL, tööriistad)", .AutoSize = True}
                AddHandler openBent.Click, Sub()
                                               If OpenBentInBending() Then window.Close()
                                           End Sub
                buttons.Controls.Add(openBent)
            End If
            window.Controls.Add(buttons)
        End If
        box.Select(0, 0)
        window.Show(Me)
    End Sub

    ''' <summary>Voldib lahtilaotuse joonise nurkade järgi ja salvestab 3D mudeli (STEP, STL ja 3D DXF).</summary>
    Private Sub ExportBentModel()
        Try
            If lastFlatBlank Is Nothing OrElse lastFlatMarks Is Nothing OrElse Not (lastFlatThickness > 0) Then Return
            Dim folder As String
            Using dialog As New FolderBrowserDialog With {.Description = "Vali kaust 3D mudeli jaoks", .UseDescriptionForTitle = True}
                If lastFolder IsNot Nothing Then dialog.SelectedPath = lastFolder
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                folder = dialog.SelectedPath
            End Using
            lastFolder = folder
            Using operation = Diagnostics.BeginOperation("Pinnalaotus: 3D mudel", "Kaust=" & folder)
                Dim mesh = BentModelBuilder.Build(lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness)
                Dim rawName = If(String.IsNullOrWhiteSpace(nameBox.Text), "detail", nameBox.Text.Trim())
                Dim baseName = String.Join("_", rawName.Split(Path.GetInvalidFileNameChars())) & "_painutatud"
                Dim stepFile = Path.Combine(folder, baseName & ".step")
                Dim stlFile = Path.Combine(folder, baseName & ".stl")
                Dim dxfFile = Path.Combine(folder, baseName & "_3D.dxf")
                For Each target In {stepFile, stlFile, dxfFile}
                    If File.Exists(target) Then Throw New IOException("Fail on juba olemas: " & target)
                Next
                Dim stepNote As String
                Try
                    Dim faceCount = BentSolidStep.Write(stepFile, baseName, lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness)
                    stepNote = "STEP: tahkis, " & faceCount.ToString(CultureInfo.CurrentCulture) & " tahku."
                Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException
                    stepNote = "STEP-i ei tehtud: " & ex.Message
                    stepFile = ""
                End Try
                mesh.WriteStl(stlFile)
                mesh.WriteDxf(dxfFile)
                operation.Complete("STEP=" & stepFile & Environment.NewLine & "STL=" & stlFile & Environment.NewLine & "DXF=" & dxfFile & Environment.NewLine & mesh.Describe() & Environment.NewLine & stepNote)
                MessageBox.Show(Me, "Salvestatud kausta " & folder & ":" & Environment.NewLine &
                                If(stepFile = "", "", Path.GetFileName(stepFile) & Environment.NewLine) &
                                Path.GetFileName(stlFile) & Environment.NewLine & Path.GetFileName(dxfFile) & Environment.NewLine & Environment.NewLine &
                                stepNote & Environment.NewLine & mesh.Describe(),
                                "3D mudel", MessageBoxButtons.OK, MessageBoxIcon.Information)
            End Using
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "3D mudeli salvestamine", ex, lastFolder)
        End Try
    End Sub

    ''' <summary>Kirjutab painutatud detaili tahkisena STEP-iks (ajutisse kausta) ja avab selle Painutuses nagu tavalise STEP-i:
    ''' lahtilaotus töökoja mahaarvamistega (PL), tööriistad, pingi kontroll ja lõike-DXF painde joontega.</summary>
    Private Function OpenBentInBending() As Boolean
        Try
            If lastFlatBlank Is Nothing OrElse lastFlatMarks Is Nothing OrElse Not (lastFlatThickness > 0) Then Return False
            Dim rawName = If(String.IsNullOrWhiteSpace(nameBox.Text), "detail", nameBox.Text.Trim())
            Dim baseName = String.Join("_", rawName.Split(Path.GetInvalidFileNameChars()))
            Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "painutatud")
            Directory.CreateDirectory(folder)
            Dim stepFile = Path.Combine(folder, baseName & ".step")
            Using operation = Diagnostics.BeginOperation("Pinnalaotus: ava Painutuses", "STEP=" & stepFile)
                Dim faceCount = BentSolidStep.Write(stepFile, baseName, lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness)
                operation.Complete("Tahke " & faceCount.ToString(CultureInfo.InvariantCulture))
            End Using
            Try
                bentPreview = PreviewQuads(BentModelBuilder.Build(lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness))
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException
                bentPreview = Nothing
                Diagnostics.EventInfo("Pinnalaotus: 3D-vaadet ei tehtud", ex.Message, stepFile)
            End Try
            LoadStep(stepFile)
            ShowView("3d", view3dButton)
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Painutatud mudeli avamine Painutuses", ex, lastFolder)
            Return False
        End Try
    End Function

    ''' <summary>Painutatud võrk 3D-vaatele: lehe tasapind horisontaalseks (Y üles), iga kolmnurk nelinurgana (viimane tipp korduv).</summary>
    Private Shared Function PreviewQuads(mesh As BentMesh) As List(Of MeshQuad)
        Dim quads As New List(Of MeshQuad)
        Dim toView = Function(v As Double()) New Vec3(v(0), v(2), -v(1))
        For Each tri In mesh.Triangles
            Dim a = toView(mesh.Vertices(tri(0))), b = toView(mesh.Vertices(tri(1))), c = toView(mesh.Vertices(tri(2)))
            Dim ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z
            Dim nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx
            Dim length = Math.Sqrt(nx * nx + ny * ny + nz * nz)
            If length < 0.000000000001 Then Continue For
            quads.Add(New MeshQuad With {.Corners = New Vec3() {a, b, c, c}, .Normal = New Vec3(nx / length, ny / length, nz / length)})
        Next
        Return quads
    End Function

    ''' <summary>Salvestab joonise laotuse puhta lõike-DXF-ina (kontuur ja avad), nagu Lõike-DXF lahtilaotuse režiimis.</summary>
    Private Sub ExportFlatCut()
        Dim blank = If(lastFlatBlank, loadedBlank)
        If blank Is Nothing Then Return
        Try
            Using dialog As New FolderBrowserDialog With {.Description = "Vali kaust lõike-DXF-i jaoks", .UseDescriptionForTitle = True}
                If lastFolder IsNot Nothing Then dialog.SelectedPath = lastFolder
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                lastFolder = dialog.SelectedPath
            End Using
            Using operation = Diagnostics.BeginOperation("Pinnalaotus: lõike-DXF", "Kaust=" & lastFolder)
                Dim baseName = If(String.IsNullOrWhiteSpace(nameBox.Text), "loige", nameBox.Text)
                Dim written = blank.WriteCutDxf(lastFolder, baseName)
                operation.Complete("Fail=" & written & Environment.NewLine & blank.Describe())
                MessageBox.Show(Me, "Salvestatud: " & written, "Lõike-DXF", MessageBoxButtons.OK, MessageBoxIcon.Information)
            End Using
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Lõike-DXF-i salvestamine", ex, lastFolder)
        End Try
    End Sub
End Class
