Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms

' DXF-i ettevalmistus ilma välise mootorita (1.6.0): kui lugeja ei saa joonist täielikult kasutada (plokid, SPLINE, kaarega polüjoon
' PART_NAME-režiimis, pööratud tasand), tehakse kõigepealt täpne teisendus (NativeDxfPreparation, ainult teistpidi ringid/kaared) ja
' muidu netDxf-iga DxfNormalization (plokid lahti, kõverad lõikudeks). Hoiatused lähevad logisse ja kasutajale teatena.
' DWG (parandaja, puhastaja): sisseehitatud lugeja teisendab DXF-iks (NativeDwgConversion.TryConvertForExtraction).
Friend Module DrawingInputPreparation
    ' The part reader reads more than the contour repair engine (LINE/ARC/CIRCLE only),
    ' so only part extraction may skip preparation for a drawing the reader fully uses.
    Public Async Function PrepareIfRequiredAsync(owner As IWin32Window, filename As String, Optional forPartExtraction As Boolean = False) As Task(Of String)
        If Not Await Task.Run(Function() If(forPartExtraction, DxfSorter.DxfPreparation.NeedsPreparationForExtraction(filename), DxfSorter.DxfPreparation.NeedsNormalization(filename))) Then Return filename
        Dim output = Path.Combine(DxfSorter.PreparedFolders.NewFolder(), Path.GetFileNameWithoutExtension(filename) & "_ettevalmistatud.dxf")
        If Await Task.Run(Function() DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(filename, output)) Then
            Diagnostics.EventInfo("DXF-i täpne ettevalmistus", "Sisend=" & filename & Environment.NewLine & "Väljund=" & output & Environment.NewLine & "Vastupidise suunaga tasapinnalised ringid/kaared teisendati täpselt.")
            Return output
        End If
        Dim result = Await Task.Run(Function() DxfSorter.DxfNormalization.Normalize(filename, output))
        Diagnostics.EventInfo("DXF-i ettevalmistus (netDxf)", "Sisend=" & filename & Environment.NewLine & "Väljund=" & output & Environment.NewLine & "Objekte=" & result.Entities.ToString() & Environment.NewLine & String.Join(Environment.NewLine, result.Warnings))
        For Each warning In result.Warnings : Diagnostics.Warn("DXF-i ettevalmistus", warning, filename) : Next
        If result.Skipped.Count > 0 AndAlso owner IsNot Nothing Then
            MessageBox.Show(owner, String.Join(Environment.NewLine, result.Warnings), "DXF-i ettevalmistus", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End If
        Return output
    End Function

    ' DWG → DXF sisseehitatud lugejaga tööriistade (parandaja, puhastaja) jaoks; DXF tagastatakse muutmata.
    Public Function ConvertDwgIfNeeded(owner As IWin32Window, filename As String) As String
        If Not (Path.GetExtension(filename).Equals(".dwg", StringComparison.OrdinalIgnoreCase) OrElse DxfSorter.Drawing.IsDwgFile(filename)) Then Return filename
        Dim converted = Path.Combine(DxfSorter.PreparedFolders.NewFolder(), Path.GetFileNameWithoutExtension(filename) & ".dxf")
        Dim reason As String = Nothing, skipped As String = Nothing, skippedGeometry As String = Nothing
        If Not DxfSorter.NativeDwgConversion.TryConvertForExtraction(filename, converted, reason, skipped, skippedGeometry, Sub(message) Diagnostics.EventInfo("DWG-i eelkontroll", message, filename)) Then
            Throw New InvalidDataException("Sisseehitatud DWG-lugeja ei saanud joonist teisendada: " & reason & Environment.NewLine & "Salvesta joonis CAD-programmis DXF-ina (AutoCAD 2000 või uuem).")
        End If
        If skipped IsNot Nothing Then Diagnostics.Warn("DWG teisendus", DxfSorter.NativeDwgConversion.DescribeSkipped(skipped, skippedGeometry), filename)
        Return converted
    End Function
End Module
