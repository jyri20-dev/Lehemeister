Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.Import
Imports DxfSorter.StepImport

Partial Friend Class BendCheckForm
    Private pdfLayout As FlatPattern

    ' 1.13.44 (kasutaja 21.12.2026: "seda keerulist tabelit ei soovi üldse"): PDF loetakse automaatselt (vaate liik, mõõtkava
    ' nurgatemplist). Kui ei õnnestu, tuleb lühike teade, mida täpselt ei leitud. Käsitsi valiku aken (ImportForm) avaneb ainult
    ' siis, kui faili avamisel hoitakse all Shift-klahvi.
    Private Sub OpenPdf(fileName As String)
        If (Control.ModifierKeys And Keys.Shift) = Keys.Shift Then
            OpenPdfManually(fileName)
            Return
        End If
        Dim reasons As New List(Of String)
        Try
            reasons.AddRange(PdfBendMarks.Read(fileName).Notes)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            reasons.Add("Paindemärke ei saanud lugeda: " & ex.Message)
        End Try
        Dim facts = DrawingFactsFor(fileName, Nothing)
        Dim scale = If(Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0, facts.DrawingScale, 1.0)
        ' 1.13.80 (kasutaja 22.12.2026, 603671A): PDF võib olla trükitud "mahuta lehele", siis ei ole 1:2 tegelikult 1:2 (viga ~3%).
        ' Mõõtkava võetakse joonisel olevate mõõtude järgi, kui vähemalt kaks neist sama kinnitavad.
        Dim sheet As DxfSorter.DrawingScene = Nothing
        Try
            sheet = PdfSheetDimensions.ReadScene(fileName, 1)
            Dim guess = DxfSorter.AutoDimensions.GuessScale(sheet)
            If guess.Confirmed Then scale = guess.Factor
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Ava PDF", "Mõõtkava ei saanud joonise mõõtudest lugeda: " & ex.Message, fileName)
        End Try
        Try
            Dim options As New PdfImportOptions With {.BendingGeometry = True, .IncludeTexts = False, .ScaleFactor = scale}
            Dim drawing = PdfBendDrawing.Analyze(PdfImporter.Import(fileName, options), PdfBendView.Automatic)
            Dim length = 0.0
            If drawing.SideProfiles IsNot Nothing AndAlso sheet IsNot Nothing Then length = LengthFromViews(fileName, sheet, scale)
            If drawing.SideProfiles IsNot Nothing AndAlso Not (length > 0) Then
                Dim answer = UiMessage.AskText("PDF-is on painutatud detaili külgvaade (mõõtkava 1:" & Fmt(scale) & ")." & Environment.NewLine &
                                                                       "Sisesta painde pikkus (mm):", "Ava PDF", "")
                If String.IsNullOrWhiteSpace(answer) Then Return
                If Not Bending.BendInput.TryNumber(answer, length) Then Throw New InvalidDataException("Painde pikkus peab olema arv (mm).")
            End If
            Dim measured = drawing.SideProfiles IsNot Nothing AndAlso length = LengthFromViews(fileName, sheet, scale)
            LoadPdfGeometry(fileName, drawing, length)
            If measured Then stepLabel.Text &= Environment.NewLine & MeasuredLengthNote(length)
            Return
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException
            reasons.Add(ex.Message)
        End Try
        If sheet IsNot Nothing AndAlso TryBentView(fileName, sheet, scale, facts.Thickness) Then Return
        Diagnostics.EventInfo("Ava PDF", "Automaatselt ei loetud, avan vaate valiku: " & String.Join(" ", reasons), fileName)
        ' Automaatselt ei õnnestunud: vaade valitakse aknas kastiga (enne tuli ainult teade ja detail jäi avamata).
        If sheet IsNot Nothing AndAlso sheet.Entities.Count > 0 Then
            Using dialog As New ImportForm(fileName, forBending:=True, scale:=scale)
                If dialog.ShowDialog(Me) = DialogResult.OK AndAlso dialog.ResultBendDrawing IsNot Nothing Then LoadPdfGeometry(fileName, dialog.ResultBendDrawing, dialog.ResultBendLength)
            End Using
            Return
        End If
        Dim shown = reasons.Where(Function(r) Not String.IsNullOrWhiteSpace(r)).Distinct().ToList()
        If shown.Count = 0 Then shown.Add("Joonisel ei leitud lahtilaotust paindemärgetega (DOWN/UP nurk R) ega painutatud detaili külgvaadet.")
        Throw New InvalidDataException("PDF-ist ei saanud detaili automaatselt lugeda:" & Environment.NewLine & "• " & String.Join(Environment.NewLine & "• ", shown) &
                                       Environment.NewLine & Environment.NewLine & "Käsitsi valikuga avamiseks hoia faili avamisel all Shift-klahvi.")
    End Sub

    ''' <summary>Joonise lehelt leitud painutatud lehe külgvaade mõõtude tabelisse (AutoDimensions.FindBentProfile).</summary>
    Private Function TryBentView(fileName As String, sheet As DxfSorter.DrawingScene, scale As Double, knownThickness As Double) As Boolean
        Dim why As String = Nothing
        Dim profile = DxfSorter.AutoDimensions.FindBentProfile(sheet, scale, why)
        If profile Is Nothing Then Return False
        Dim t = Math.Round(profile.Thickness * 2) / 2
        If Double.IsFinite(knownThickness) AndAlso knownThickness > 0 Then
            If Math.Abs(profile.Thickness - knownThickness) > Math.Max(0.3, knownThickness * 0.08) Then Return False
            t = knownThickness
        ElseIf profile.Thickness > 25 OrElse Math.Abs(profile.Thickness - t) > Math.Max(0.15, t * 0.04) Then
            Return False
        End If
        If t <= 0 Then Return False
        Dim text = "PDF-is on painutatud detaili külgvaade: " & String.Join(" | ", profile.Sides.Select(Function(s) Fmt(Math.Round(s, 1)))) & " mm, nurk " &
            String.Join(" | ", profile.Angles.Select(Function(a) Fmt(Math.Round(Math.Abs(a), 1)) & "°")) & ", paksus " & Fmt(t) & " mm."
        ' 1.13.82 (kasutaja 22.12.2026: "suudaks painde pikkuse ise tuvastada"): pikkus kohakuti olevast vaatest; küsitakse ainult siis,
        ' kui seda ei leitud.
        Dim length = LengthFromViews(fileName, sheet, scale)
        Dim measured = length > 0
        Dim answer = If(measured, Fmt(length), UiMessage.AskText(text & Environment.NewLine & "Painde pikkust ei leitud jooniselt. Sisesta painde pikkus (mm):", "Ava PDF", ""))
        If String.IsNullOrWhiteSpace(answer) Then Return True
        If Not Bending.BendInput.TryNumber(answer, length) OrElse length < CDbl(partWidthBox.Minimum) OrElse length > CDbl(partWidthBox.Maximum) Then
            Throw New InvalidDataException("Painde pikkus peab olema " & Fmt(CDbl(partWidthBox.Minimum)) & "–" & Fmt(CDbl(partWidthBox.Maximum)) & " mm.")
        End If
        ResetDetail()
        thicknessBox.Text = Fmt(t)
        Dim materialNote = AutoSelectMaterial(fileName, t)
        outerOption.Checked = True
        FillProfileRows(profile.Sides.Select(Function(s) Math.Round(s, 2)).ToList(), profile.Angles.Select(Function(a) Math.Round(a, 1)).ToList())
        partWidthBox.Value = CDec(length)
        nameBox.Text = Path.GetFileNameWithoutExtension(fileName)
        openedProgram = fileName
        RecalculateNow()
        stepLabel.Text = String.Join(Environment.NewLine, {"Külgvaade PDF-ist (mõõtkava 1:" & Fmt(Math.Round(scale, 3)) & ") · " & Path.GetFileName(fileName), materialNote, If(measured, MeasuredLengthNote(length), ""),
            "Mõõdud on võetud joonise joontest: võrdle neid joonise mõõtude ja lahtilaotusega.", "Avasid ja kuju külgvaates ei ole: salvestada saab ainult pingi programmi, lõike-DXF tee lahtilaotuse vaatest."}.Where(Function(s) s <> ""))
        Return True
    End Function

    ''' <summary>Painde pikkus külgvaatega kohakuti olevast vaatest, mm; 0, kui ei leitud või ei mahu pikkuse lahtri piiridesse.</summary>
    Private Function LengthFromViews(fileName As String, sheet As DxfSorter.DrawingScene, scale As Double) As Double
        If sheet Is Nothing Then Return 0
        Try
            Dim length = BentFlatView.BendLength(sheet, DxfSorter.AutoDimensions.FindBentProfile(sheet, scale), scale)
            Return If(Double.IsFinite(length) AndAlso length >= CDbl(partWidthBox.Minimum) AndAlso length <= CDbl(partWidthBox.Maximum), length, 0)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Ava PDF", "Painde pikkust ei saanud vaadetest lugeda: " & ex.Message, fileName)
            Return 0
        End Try
    End Function

    Private Shared Function MeasuredLengthNote(length As Double) As String
        Return "Painde pikkus " & Fmt(length) & " mm on mõõdetud joonise teisest vaatest: võrdle joonisega."
    End Function

    Private Sub OpenPdfManually(fileName As String)
        Using dialog As New ImportForm(fileName, forBending:=True)
            If dialog.ShowDialog(Me) <> DialogResult.OK OrElse dialog.ResultBendDrawing Is Nothing Then Return
            LoadPdfGeometry(fileName, dialog.ResultBendDrawing, dialog.ResultBendLength)
        End Using
    End Sub

    Private Sub LoadPdfGeometry(fileName As String, drawing As PdfBendDrawing, length As Double)
        openedProgram = ""
        If drawing.SideProfiles IsNot Nothing Then
            If Not Double.IsFinite(length) OrElse length < CDbl(partWidthBox.Minimum) OrElse length > CDbl(partWidthBox.Maximum) Then
                Throw New InvalidDataException("Painde pikkus peab olema " & Fmt(CDbl(partWidthBox.Minimum)) & "–" & Fmt(CDbl(partWidthBox.Maximum)) & " mm.")
            End If
            LoadSideProfiles(fileName, drawing.SideProfiles, length)
            Return
        End If

        If drawing.ProfileLayout IsNot Nothing Then
            LoadFlatDxf(fileName, drawing.ProfileLayout)
            Return
        End If

        Dim pattern = drawing.FlatLayout
        CloseStep()
        pdfLayout = pattern
        nameBox.Text = Path.GetFileNameWithoutExtension(fileName)
        stepLabel.Text = "PDF-laotus · " & Fmt(pattern.Width) & " × " & Fmt(pattern.Height) & " mm"
        SetInputMode("pdf-layout")
        FillProtocol(New List(Of BendProtocolRow))
        ShowView("flat")
        dirty = False
        RecalculateNow()
    End Sub

    Private Sub ShowPdfLayout()
        Dim thicknessMm = Thickness()
        Dim validThickness = Double.IsFinite(thicknessMm) AndAlso thicknessMm > 0 AndAlso thicknessMm <= 50
        pdfLayout.Thickness = thicknessMm
        flatCanvas.DisplayPattern(pdfLayout, "PDF-i laotus", unknownDirection:=True)
        ShowBendSelection(-1)
        ShowRadius(Double.NaN, Double.NaN)
        ClearSimulation("")
        simLabel.Visible = False
        Dim dimensions = Fmt(pdfLayout.Width) & " × " & Fmt(pdfLayout.Height) & " mm"
        summaryFlat.Text = "Laotus " & dimensions
        summaryFlat.ForeColor = ForeColor
        summaryTools.Text = If(validThickness, "Paksus " & Fmt(pdfLayout.Thickness) & " mm", "Sisesta lehe paksus.")
        detailLabel.Text = pdfLayout.Holes.Count.ToString() & " ava · " & pdfLayout.BendLines.Count.ToString() & " märgistusjoont"
        warningLabel.Text = ""
        machineLabel.Text = ""
        ShowStatus(If(validThickness,
            New BendCheckStatus With {.State = BendCheckState.Incomplete, .Icon = "○", .Title = "PDF-laotus", .Detail = "Kontuur on ekspordiks valmis."},
            BendStatus.NoInput("Sisesta lehe paksus võttes aluseks joonise.")))
        exportButton.Enabled = validThickness
    End Sub

    Private Sub CheckPdfBendImport(samples As String, problems As List(Of String))
        Dim options As New PdfImportOptions With {.BendingGeometry = True, .IncludeTexts = False, .ScaleFactor = 2}
        Try
            Dim side = Path.Combine(samples, "kulg-loigud.pdf")
            LoadPdfGeometry(side, PdfBendDrawing.Analyze(PdfImporter.Import(side, options), PdfBendView.Automatic), length:=125)
            If inputMode <> "drawing" OrElse current Is Nothing OrElse current.BendCount <> 1 OrElse Not exportButton.Enabled OrElse currentView <> "3d" OrElse
                Math.Abs(current.Thickness - 3) > 0.01 OrElse partWidthBox.Value <> 125 Then
                problems.Add("PDF-i külgvaade ei andnud Painutuses eksporditavat laotust.")
            Else
                Dim fromPdf = current
                ShowView("flat")
                Application.DoEvents()
                flatCanvas.CheckBendClick(New FlatBendLine With {.X1 = fromPdf.BendLines(0), .X2 = fromPdf.BendLines(0), .Y2 = 125}, 0)
                If Not selectedBendLabel.Text.StartsWith("P1") OrElse Not selectedBendLabel.Text.Contains("välis-R") Then
                    problems.Add("PDF-i painde valimisel puudub sama raadiuste riba.")
                End If
                Dim measureProblem = flatCanvas.CheckMeasureClick()
                If measureProblem IsNot Nothing Then problems.Add(measureProblem)
                SetInputMode("sketch")
                sketchCanvas.DrawRightAngleSmoke()
                FinishSketch()
                If current Is Nothing OrElse current.BendCount <> 1 OrElse Not current.Angles.SequenceEqual(fromPdf.Angles) OrElse
                    Not current.Ups.SequenceEqual(fromPdf.Ups) OrElse Math.Abs(current.RadiusAt(0) - fromPdf.RadiusAt(0)) > 0.01 OrElse
                    Math.Abs(current.FlatLength - fromPdf.FlatLength) > 0.01 OrElse
                    current.OuterSegments.Where(Function(segment, index) Math.Abs(segment - fromPdf.OuterSegments(index)) > 0.01).Any() Then
                    problems.Add("Sama paine PDF-ist ja Joonista tööriistast andis erineva tulemuse.")
                End If
                sketchCanvas.Clear()
            End If

            Dim flat = Path.Combine(samples, "laotus.pdf")
            LoadPdfGeometry(flat, PdfBendDrawing.Analyze(PdfImporter.Import(flat, options), PdfBendView.Automatic), length:=0)
            If inputMode <> "pdf-layout" OrElse currentView <> "flat" OrElse pdfLayout Is Nothing OrElse pdfLayout.Holes.Count <> 1 OrElse
                pdfLayout.BendLines.Count <> 1 OrElse Not exportButton.Enabled OrElse view3dButton.Enabled Then
                problems.Add("PDF-i kontuur, ava või paindejoon puudub laotuse vaates.")
            End If

            Dim marked = Path.Combine(samples, "paindejooned.pdf")
            LoadPdfGeometry(marked, PdfBendDrawing.Analyze(PdfImporter.Import(marked, options), PdfBendView.Automatic), length:=0)
            If inputMode <> "flat-dxf" OrElse current Is Nothing OrElse current.BendCount <> 1 OrElse pdfLayout IsNot Nothing OrElse
                Not view3dButton.Enabled OrElse Math.Abs(current.FlatLength - 100) > 0.05 Then
                problems.Add("PDF-i paindejoon ei jõudnud 3D-profiili või vana kontuur jäi aktiivseks.")
            End If

            Dim unmarked = Path.Combine(samples, "joonteta.pdf")
            Dim unmarkedPdf = PdfImporter.Import(unmarked, options)
            Try
                PdfBendDrawing.Analyze(unmarkedPdf, PdfBendView.Automatic)
                problems.Add("Automaattuvastus näitas paindemärkideta ebaselget vaadet laotusena.")
            Catch ex As InvalidDataException
                LoadPdfGeometry(unmarked, PdfBendDrawing.Analyze(unmarkedPdf, PdfBendView.FlatLayout), length:=0)
                If inputMode <> "pdf-layout" OrElse pdfLayout Is Nothing OrElse Not exportButton.Enabled Then
                    problems.Add("Käsitsi valitud märgisteta PDF-laotus ei avanenud.")
                End If
            End Try
            OpenPairedTray(Path.Combine(samples, "paired-tray.dxf"), Path.Combine(samples, "paired-tray.pdf"))
            If inputMode <> "tray" OrElse currentView <> "3d" OrElse trayDrawing Is Nothing OrElse Not exportButton.Enabled OrElse
                trayDrawing.Pattern.Holes.Count <> 2 OrElse pairedAutoTools.Length = 0 OrElse
                trayResults.Length <> 2 OrElse trayResults.SelectMany(Function(section) section.Angles).Any(Function(angle) angle <> 135) Then
                problems.Add("DXF + PDF ei avanud paindeinfoga karpi või ei valinud tööriistu.")
            End If
        Finally
            SetInputMode("manual")
        End Try
    End Sub
End Class
