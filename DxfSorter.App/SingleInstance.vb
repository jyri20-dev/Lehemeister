Imports System.Threading
Imports System.Windows.Forms

''' <summary>
''' 1.13.75 (kasutaja 22.12.2026 teavitusala pildiga: "ei ole vaja, et 3 erinevat Lehemeistrit seal all on, peaks ikka 1 olema"):
''' üks Lehemeister Windowsi kasutaja seansi kohta. Akna sulgemine jätab programmi teavitusalasse tööle (postkast); uus käivitus
''' tegi seni teise protsessi ja teise ikooni. Nüüd äratab uus käivitus juba töötava akna ja lõpetab ise. Uuenduse järel
''' taaskäivitus ootab, kuni vana protsess on lõppenud.
''' </summary>
Friend NotInheritable Class SingleInstance
    Private Sub New()
    End Sub

    ' Local\ = selle Windowsi sisselogimise seansi piires (kaugtöölaual on igal kasutajal oma).
    Private Shared ReadOnly BaseName As String = "Local\Lehemeister-" & Environment.UserName.Replace("\", "_")
    Private Shared ownMutex As Mutex

    ''' <summary>True = see protsess on ainus Lehemeister. waitForPrevious: uuenduse järel oota vana protsessi lõppu (kuni 20 s).</summary>
    Friend Shared Function Claim(waitForPrevious As Boolean) As Boolean
        Dim created As Boolean
        Try
            ownMutex = New Mutex(True, BaseName & "-programm", created)
        Catch ex As UnauthorizedAccessException
            Return True
        End Try
        If created Then Return True
        Try
            If ownMutex.WaitOne(If(waitForPrevious, 20000, 0)) Then Return True
        Catch ex As AbandonedMutexException
            ' Eelmine Lehemeister lõppes ootamatult: lukk on nüüd selle protsessi oma.
            Return True
        End Try
        ownMutex.Dispose()
        ownMutex = Nothing
        Return False
    End Function

    ''' <summary>Palu juba töötaval Lehemeistril aken ette tuua.</summary>
    Friend Shared Sub WakeRunning()
        Try
            Using signal = EventWaitHandle.OpenExisting(BaseName & "-ava")
                signal.Set()
            End Using
        Catch ex As WaitHandleCannotBeOpenedException
            ' Töötav Lehemeister alles käivitub: aken tuleb niikuinii ette.
        Catch ex As UnauthorizedAccessException
        End Try
    End Sub

    ''' <summary>Oota teise käivituse palvet ja too aken ette (taustalõim, aken akna lõimel).</summary>
    Friend Shared Sub Listen(window As Form, restore As Action)
        Dim signal As EventWaitHandle
        Try
            signal = New EventWaitHandle(False, EventResetMode.AutoReset, BaseName & "-ava")
        Catch ex As UnauthorizedAccessException
            Return
        End Try
        Dim listener As New Thread(Sub()
                                       Do
                                           signal.WaitOne()
                                           If window.IsDisposed Then Exit Do
                                           If Not window.IsHandleCreated Then Continue Do
                                           Try
                                               window.BeginInvoke(restore)
                                           Catch ex As ObjectDisposedException
                                               Exit Do
                                           Catch ex As InvalidOperationException
                                               ' Aken alles loob või sulgeb oma akent: järgmine palve proovib uuesti.
                                           End Try
                                       Loop
                                   End Sub) With {.IsBackground = True, .Name = "Lehemeister: üks programm"}
        listener.Start()
    End Sub

    ''' <summary>Programmi lõpus (enne uuendaja käivitamist), et järgmine Lehemeister saaks kohe alata.</summary>
    Friend Shared Sub Release()
        If ownMutex Is Nothing Then Return
        Try
            ownMutex.ReleaseMutex()
        Catch ex As ApplicationException
        End Try
        ownMutex.Dispose()
        ownMutex = Nothing
    End Sub
End Class
