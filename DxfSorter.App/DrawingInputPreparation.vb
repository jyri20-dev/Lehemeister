Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms

Friend Module DrawingInputPreparation
    Public Async Function PrepareIfRequiredAsync(owner As IWin32Window, filename As String) As Task(Of String)
        If Not Await Task.Run(Function() DxfSorter.DxfPreparation.NeedsNormalization(filename)) Then Return filename
        Dim output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Prepared", Guid.NewGuid().ToString("N"), Path.GetFileNameWithoutExtension(filename) & "_ettevalmistatud.dxf")
        If Await Task.Run(Function() DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(filename, output)) Then
            Diagnostics.EventInfo("DXF-i täpne ettevalmistus", "Sisend=" & filename & Environment.NewLine & "Väljund=" & output & Environment.NewLine & "Vastupidise suunaga tasapinnalised ringid/kaared teisendati täpselt. CAD-mootorit ei kasutatud.")
            Return output
        End If
        Return CadBridge.Prepare(owner, filename, True)
    End Function
End Module
