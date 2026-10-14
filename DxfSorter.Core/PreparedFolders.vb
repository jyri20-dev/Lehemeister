Imports System.IO

' Ajutised ettevalmistuse kaustad %LOCALAPPDATA%\DxfSorter\Prepared\<guid>: neis on kliendijooniste koopiad (DWG teisendus,
' DXF-i ettevalmistus, CAD-impordi vaikekaust). Selle programmi oma kaustad kustutatakse sulgemisel ja käivitusel kõik
' üle 7 päeva vanad. Teise samal ajal töötava akna värskeid kaustu ei puudutata. CAD-impordi vaikekausta (kasutaja võib
' sinna ise PDF-i või DXF-i salvestada) sulgemisel ei kustutata, see jääb ainult 7 päeva reegli alla.
Public NotInheritable Class PreparedFolders
    Public Shared ReadOnly MaxAge As TimeSpan = TimeSpan.FromDays(7)
    Private Shared ReadOnly gate As New Object
    Private Shared ReadOnly created As New List(Of String)

    Private Sub New()
    End Sub

    Public Shared ReadOnly Property DefaultRoot As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Prepared")
        End Get
    End Property

    ''' <summary>Loob uue kausta root\&lt;guid&gt;. deleteOnExit = True: kaust kustutatakse selle sessiooni sulgemisel (DeleteSessionFolders).</summary>
    Public Shared Function NewFolder(Optional root As String = Nothing, Optional deleteOnExit As Boolean = True) As String
        Dim folder = Path.Combine(If(root, DefaultRoot), Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        If deleteOnExit Then
            SyncLock gate
                created.Add(folder)
            End SyncLock
        End If
        Return folder
    End Function

    ''' <summary>Kustutab selle sessiooni kaustad (programmi sulgemisel). Lukus fail ei peata teiste kustutamist; tagastab kustutatud kaustade arvu.</summary>
    Public Shared Function DeleteSessionFolders() As Integer
        Dim folders As String()
        SyncLock gate
            folders = created.ToArray()
            created.Clear()
        End SyncLock
        Return folders.Count(Function(folder) TryDelete(folder))
    End Function

    ''' <summary>Kustutab root-i alamkaustad, mille uusim fail või alamkaust on vanem kui maxAge (programmi käivitusel); tagastab kustutatud kaustade arvu.</summary>
    Public Shared Function DeleteOlderThan(root As String, maxAge As TimeSpan, nowUtc As DateTime) As Integer
        If Not Directory.Exists(root) Then Return 0
        Dim deleted = 0
        For Each folder In Directory.EnumerateDirectories(root)
            Try
                If nowUtc - LastActivityUtc(folder) > maxAge AndAlso TryDelete(folder) Then deleted += 1
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        Next
        Return deleted
    End Function

    Private Shared Function LastActivityUtc(folder As String) As DateTime
        Dim latest = Directory.GetLastWriteTimeUtc(folder)
        For Each entry In Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            Dim time = File.GetLastWriteTimeUtc(entry)
            If time > latest Then latest = time
        Next
        Return latest
    End Function

    Private Shared Function TryDelete(folder As String) As Boolean
        Try
            If Directory.Exists(folder) Then Directory.Delete(folder, True)
            Return True
        Catch ex As IOException
            Return False
        Catch ex As UnauthorizedAccessException
            Return False
        End Try
    End Function
End Class
