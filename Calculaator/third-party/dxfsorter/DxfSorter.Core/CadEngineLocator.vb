Imports System.IO

' Use only the packaged runtime, the owning source checkout, or an explicitly
' selected package. Never select an unrelated Python interpreter from PATH.
Public NotInheritable Class CadEngineLocation
    Public ReadOnly Property PackageRoot As String
    Public ReadOnly Property Python As String
    Public ReadOnly Property Worker As String

    Friend Sub New(root As String, script As String)
        PackageRoot = root
        Python = Path.Combine(root, "StepTools", "runtime", "python.exe")
        Worker = script
    End Sub
End Class

Public Module CadEngineLocator
    Public Const HomeVariable As String = "DXFSORTER_ENGINE_HOME"

    Public Function Resolve(baseDirectory As String, workerRelativePath As String, Optional configuredHome As String = Nothing) As CadEngineLocation
        Dim roots = SearchRoots(baseDirectory, configuredHome)
        For Each root In roots
            Dim worker = WorkerPath(root, workerRelativePath)
            If File.Exists(Path.Combine(root, "StepTools", "runtime", "python.exe")) AndAlso File.Exists(worker) Then
                Return New CadEngineLocation(root, worker)
            End If
        Next
        Throw New InvalidOperationException("CAD/STEP/PDF-mootorit ei leitud. Lähtekoodist käivitamisel käivita hoidla kaustas Setup-CadEngine.cmd. " &
            "EXE kasutamisel paki kogu Windowsi ZIP lahti, kaasa arvatud StepTools ja CadTools. " &
            HomeVariable & " võib osutada täieliku paketi kaustale." & Environment.NewLine &
            "Kontrollitud kaustad: " & String.Join("; ", roots) & Environment.NewLine &
            "Vajalikud failid: StepTools/runtime/python.exe ja " & workerRelativePath)
    End Function

    ' FreeCAD macros need the scripts, but do not need our Python runtime.
    Public Function ResolveScript(baseDirectory As String, workerRelativePath As String, Optional configuredHome As String = Nothing) As String
        Dim roots = SearchRoots(baseDirectory, configuredHome)
        For Each root In roots
            Dim worker = WorkerPath(root, workerRelativePath)
            If File.Exists(worker) Then Return worker
        Next
        Throw New FileNotFoundException("CAD-i skript puudub: " & workerRelativePath & ". Paki täielik Windowsi ZIP lahti või käivita Setup-CadEngine.cmd. Kontrollitud kaustad: " & String.Join("; ", roots))
    End Function

    Private Function WorkerPath(root As String, relativePath As String) As String
        If Path.IsPathRooted(relativePath) Then Throw New ArgumentException("Mootori skripti tee peab olema suhteline.", NameOf(relativePath))
        Dim result = Path.GetFullPath(Path.Combine(root, relativePath.Replace("/"c, Path.DirectorySeparatorChar)))
        If Not result.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) Then
            Throw New ArgumentException("Mootori skript peab asuma paketi kaustas.", NameOf(relativePath))
        End If
        Return result
    End Function

    Private Function SearchRoots(baseDirectory As String, configuredHome As String) As List(Of String)
        Dim roots As New List(Of String)
        If Not String.IsNullOrWhiteSpace(configuredHome) Then roots.Add(Path.GetFullPath(configuredHome))
        Dim appRoot = Path.GetFullPath(baseDirectory)
        If Not roots.Contains(appRoot, StringComparer.OrdinalIgnoreCase) Then roots.Add(appRoot)
        Dim ancestor = Directory.GetParent(appRoot)
        While ancestor IsNot Nothing
            ' Restrict upward searches to the checkout that owns this binary.
            If File.Exists(Path.Combine(ancestor.FullName, "DxfSorter.sln")) AndAlso
                File.Exists(Path.Combine(ancestor.FullName, "DxfSorter.App", "DxfSorter.App.vbproj")) Then
                If Not roots.Contains(ancestor.FullName, StringComparer.OrdinalIgnoreCase) Then roots.Add(ancestor.FullName)
                Exit While
            End If
            ancestor = ancestor.Parent
        End While
        Return roots
    End Function
End Module
