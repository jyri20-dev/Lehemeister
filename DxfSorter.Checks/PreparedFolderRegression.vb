Imports System.IO

' Ajutised ettevalmistuse kaustad (kliendijooniste koopiad) ei tohi kasutaja profiili koguneda: oma sessiooni kaustad
' kustutatakse sulgemisel, käivitusel kõik üle 7 päeva vanad; teise akna värsked kaustad, CAD-impordi vaikekaust ja lukus fail
' ei peata koristust ega kao enne aega.
Module PreparedFolderRegression
    Public Sub Run()
        Dim root = Path.Combine(Path.GetTempPath(), "DxfSorter-prepared-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(root)
        Try
            Dim now = DateTime.UtcNow
            Dim old = Folder(root, "old", now - TimeSpan.FromDays(8))
            Dim recentFile = Folder(root, "old-with-recent-file", now - TimeSpan.FromDays(30))
            File.SetLastWriteTimeUtc(Path.Combine(recentFile, "joonis.dxf"), now - TimeSpan.FromDays(1))
            Dim fresh = Folder(root, "fresh", now - TimeSpan.FromDays(6))
            Dim deleted = DxfSorter.PreparedFolders.DeleteOlderThan(root, DxfSorter.PreparedFolders.MaxAge, now)
            If deleted <> 1 OrElse Directory.Exists(old) Then Throw New Exception("Üle 7 päeva vana kaust tuleb käivitusel kustutada (kustutati " & deleted & ")")
            If Not Directory.Exists(recentFile) OrElse Not Directory.Exists(fresh) Then Throw New Exception("Värske sisuga kausta ei tohi kustutada")
            If DxfSorter.PreparedFolders.DeleteOlderThan(Path.Combine(root, "puudub"), DxfSorter.PreparedFolders.MaxAge, now) <> 0 Then Throw New Exception("Puuduv juurkaust ei ole viga")
            ' Sulgemisel: ainult selle sessiooni kaustad, lukus fail ei peata teisi; CAD-impordi vaikekaust (deleteOnExit:=False) jääb.
            Dim first = DxfSorter.PreparedFolders.NewFolder(root), second = DxfSorter.PreparedFolders.NewFolder(root), locked = DxfSorter.PreparedFolders.NewFolder(root)
            Dim import = DxfSorter.PreparedFolders.NewFolder(root, deleteOnExit:=False)
            File.WriteAllText(Path.Combine(first, "a.dxf"), "0" & vbLf & "EOF" & vbLf)
            Using hold As New FileStream(Path.Combine(locked, "lukus.dxf"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)
                Dim removed = DxfSorter.PreparedFolders.DeleteSessionFolders()
                If Directory.Exists(first) OrElse Directory.Exists(second) Then Throw New Exception("Sessiooni kaustad tuleb sulgemisel kustutada")
                If OperatingSystem.IsWindows() AndAlso removed <> 2 Then Throw New Exception("Lukus failiga kaust jääb alles, teised kustutatakse (kustutati " & removed & ")")
            End Using
            If Not Directory.Exists(import) Then Throw New Exception("CAD-impordi vaikekausta ei tohi sulgemisel kustutada (7 päeva reegel)")
            If Not Directory.Exists(fresh) OrElse Not Directory.Exists(recentFile) Then Throw New Exception("Teiste akende kaustu ei tohi sulgemisel kustutada")
            If DxfSorter.PreparedFolders.DeleteSessionFolders() <> 0 Then Throw New Exception("Sessiooni kaustad kustutatakse ainult üks kord")
            Console.WriteLine("PASS: ajutised ettevalmistuse kaustad: oma sessiooni omad sulgemisel, üle 7 päeva vanad käivitusel; värsked, CAD-impordi vaikekaust ja lukus failiga kaustad jäävad.")
        Finally
            Directory.Delete(root, True)
        End Try
    End Sub

    Private Function Folder(root As String, name As String, time As DateTime) As String
        Dim path = IO.Path.Combine(root, name)
        Directory.CreateDirectory(path)
        Dim file = IO.Path.Combine(path, "joonis.dxf")
        IO.File.WriteAllText(file, "0" & vbLf & "EOF" & vbLf)
        IO.File.SetLastWriteTimeUtc(file, time)
        Directory.SetLastWriteTimeUtc(path, time)
        Return path
    End Function
End Module
