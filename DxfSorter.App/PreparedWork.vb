Imports System.Threading.Tasks

' Ajutiste ettevalmistuse kaustade koristus (DxfSorter.PreparedFolders): käivitusel taustal üle 7 päeva vanad, sulgemisel selle sessiooni omad.
Friend Module PreparedWork
    Public Sub Start()
        AddHandler AppDomain.CurrentDomain.ProcessExit, Sub()
                                                            Try
                                                                Dim removed = DxfSorter.PreparedFolders.DeleteSessionFolders()
                                                                If removed > 0 Then Diagnostics.EventInfo("Ajutiste kaustade koristus", "Sulgemisel kustutati selle sessiooni ettevalmistuse kaustu: " & removed.ToString())
                                                            Catch ex As Exception
                                                                Diagnostics.EventInfo("Ajutiste kaustade koristus", "Sulgemisel ei õnnestunud: " & ex.Message)
                                                            End Try
                                                        End Sub
        Task.Run(Sub()
                     Try
                         Dim removed = DxfSorter.PreparedFolders.DeleteOlderThan(DxfSorter.PreparedFolders.DefaultRoot, DxfSorter.PreparedFolders.MaxAge, DateTime.UtcNow)
                         If removed > 0 Then Diagnostics.EventInfo("Ajutiste kaustade koristus", "Käivitusel kustutati üle 7 päeva vanu ettevalmistuse kaustu: " & removed.ToString())
                     Catch ex As Exception
                         Diagnostics.EventInfo("Ajutiste kaustade koristus", "Käivitusel ei õnnestunud: " & ex.Message)
                     End Try
                 End Sub)
    End Sub
End Module
