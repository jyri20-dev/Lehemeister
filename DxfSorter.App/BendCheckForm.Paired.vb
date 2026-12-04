Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.Import
Imports DxfSorter.StepImport

Partial Friend Class BendCheckForm
    Private pairedSource As PairedTrayBlank
    Private pairedSheet As PairedBendPdf
    Private pairedOriginal As FlatPattern
    Private pairedResult As PairedFlatDrawing
    Private pairedAutoTools As String = ""

    Private ReadOnly Property HasTraySource As Boolean
        Get
            Return traySource IsNot Nothing OrElse pairedSource IsNot Nothing
        End Get
    End Property

    Private Sub ClearPairedTray()
        pairedSource = Nothing
        pairedSheet = Nothing
        pairedOriginal = Nothing
        pairedResult = Nothing
        pairedAutoTools = ""
    End Sub

    Private Function PairedTargetRadius() As Double
        Return (pairedSheet.X.Radius + pairedSheet.Y.Radius) / 2
    End Function

    Private Sub OpenPairedTray(dxf As String, pdf As String)
        Dim blank = PairedTrayBlank.Load(dxf)
        Dim sheet = PairedBendPdf.Load(pdf, blank.Width, blank.Height)
        Dim original = blank.Original(sheet.X.Marks, sheet.Y.Marks, sheet.Thickness)
        Dim primary = PairedTrayBlank.FoldedLengths(blank.Width, sheet.X.Marks, sheet.X.FinishedWidth, sheet.X.Angles(0), sheet.X.Radius, sheet.Thickness)
        Dim cross = PairedTrayBlank.FoldedLengths(blank.Height, sheet.Y.Marks, sheet.Y.FinishedWidth, sheet.Y.Angles(0), sheet.Y.Radius, sheet.Thickness)
        Dim grade = bystronic.Material(sheet.Material)
        Dim materialNote As String
        If grade IsNot Nothing Then
            materialNote = "PDF-i materjal " & grade.Name & "."
        ElseIf sheet.Material = "Stainless Steel" Then
            Dim selected = SelectedMaterial()
            grade = If(selected IsNot Nothing AndAlso selected.Name.StartsWith("1.4", StringComparison.Ordinal), selected, bystronic.Material("1.4301"))
            materialNote = "PDF-is roostevaba teras. Kontrolli Seadistusest täpset marki."
        Else
            materialNote = "PDF-ist ei tuvastatud täpset materjalimarki. Kontrolli Seadistuse materjali."
        End If

        CloseStep()
        ClearPairedTray()
        traySource = Nothing
        pairedSource = blank
        pairedSheet = sheet
        pairedOriginal = original
        If grade IsNot Nothing Then materialBox.SelectedItem = grade
        thicknessBox.Text = Fmt(sheet.Thickness)
        SetTrayRows(primary, cross, sheet.X.Angles, sheet.Y.Angles, Path.GetFileNameWithoutExtension(dxf))
        SetInputMode("tray")
        trayOriginal.Checked = False
        stepLabel.Text = "DXF + PDF · " & Fmt(blank.Width) & " × " & Fmt(blank.Height) & " mm · 4 painet" & Environment.NewLine &
            "PDF-i painutatud gabariit " & Fmt(sheet.X.FinishedWidth) & " × " & Fmt(sheet.Y.FinishedWidth) & " mm. " & materialNote
        ShowView("3d", view3dButton)
        canvas3D.SetView(-35, 25)
        dirty = False
        RecalculateNow()

        Dim match = FindToolsForRadius(PairedTargetRadius(), CurrentSetupFromInputs())
        If match.Pair Is Nothing Then
            stepLabel.Text &= Environment.NewLine & "Teadaolevatesse pingi- ja tööriistapiiridesse sobivat paari ei leitud."
            Return
        End If
        SelectTools(match.Pair.Die, match.Pair.Punch)
        pairedAutoTools = ToolsKey()
        RecalculateNow()
    End Sub
End Class
