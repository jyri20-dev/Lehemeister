Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.Import
Imports DxfSorter.StepImport

Partial Friend Class BendCheckForm
    Private pdfLayout As FlatPattern

    Private Sub OpenPdf(fileName As String)
        Using dialog As New ImportForm(fileName, forBending:=True)
            If dialog.ShowDialog(Me) <> DialogResult.OK OrElse dialog.ResultDrawing Is Nothing Then Return
            LoadPdfGeometry(fileName, dialog.ResultDrawing, dialog.ImportAsLayout, dialog.ResultBendLength)
        End Using
    End Sub

    Private Sub LoadPdfGeometry(fileName As String, drawing As VectorDrawing, asLayout As Boolean, length As Double)
        Dim document = drawing.ToDxf(includeHidden:=False)
        If Not asLayout Then
            If Not Double.IsFinite(length) OrElse length < CDbl(partWidthBox.Minimum) OrElse length > CDbl(partWidthBox.Maximum) Then
                Throw New InvalidDataException("Painde pikkus peab olema " & Fmt(CDbl(partWidthBox.Minimum)) & "–" & Fmt(CDbl(partWidthBox.Maximum)) & " mm.")
            End If
            Dim profiles = BendProfileDetector.DetectDrawing(document)
            If profiles.Count = 0 Then
                Throw New InvalidDataException("Valitud PDF-i alast ei leitud paaris paindekaarte. Vali painutatud detaili külgvaade, millel on nii sise- kui väliskaar.")
            End If
            LoadSideProfiles(fileName, profiles, length)
            Return
        End If

        Dim profile As FlatDxfProfile = Nothing
        If document.Layers.Contains(FlatPatternExport.BendLayer) Then
            Try
                profile = FlatDxfProfile.FromDrawing(document)
            Catch ex As InvalidDataException
                ' Ristküliku või karbi mudelist keerukama laotuse puhul säilita algne lõikekontuur koos märgistega.
            End Try
        End If
        If profile IsNot Nothing Then
            LoadFlatDxf(fileName, profile)
            Return
        End If

        Dim pattern = BendDrawingLayout.FromDrawing(document)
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
            Dim side = Path.Combine(samples, "kulg.pdf")
            LoadPdfGeometry(side, PdfImporter.Import(side, options), asLayout:=False, length:=125)
            If inputMode <> "drawing" OrElse current Is Nothing OrElse current.BendCount <> 1 OrElse Not exportButton.Enabled OrElse
                Math.Abs(current.Thickness - 3) > 0.01 OrElse partWidthBox.Value <> 125 Then
                problems.Add("PDF-i külgvaade ei andnud Painutuses eksporditavat laotust.")
            End If

            Dim flat = Path.Combine(samples, "laotus.pdf")
            LoadPdfGeometry(flat, PdfImporter.Import(flat, options), asLayout:=True, length:=0)
            If inputMode <> "pdf-layout" OrElse currentView <> "flat" OrElse pdfLayout Is Nothing OrElse pdfLayout.Holes.Count <> 1 OrElse
                pdfLayout.BendLines.Count <> 1 OrElse Not exportButton.Enabled OrElse view3dButton.Enabled Then
                problems.Add("PDF-i kontuur, ava või paindejoon puudub laotuse vaates.")
            End If

            Dim marked = Path.Combine(samples, "paindejooned.pdf")
            LoadPdfGeometry(marked, PdfImporter.Import(marked, options), asLayout:=True, length:=0)
            If inputMode <> "flat-dxf" OrElse current Is Nothing OrElse current.BendCount <> 1 OrElse pdfLayout IsNot Nothing OrElse
                Not view3dButton.Enabled OrElse Math.Abs(current.FlatLength - 100) > 0.05 Then
                problems.Add("PDF-i paindejoon ei jõudnud 3D-profiili või vana kontuur jäi aktiivseks.")
            End If
        Finally
            SetInputMode("manual")
        End Try
    End Sub
End Class
