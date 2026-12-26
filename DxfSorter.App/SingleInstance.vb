Imports System.Collections.Generic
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
        If created Then
            OpenSignals()
            Return True
        End If
        Try
            If ownMutex.WaitOne(If(waitForPrevious, 20000, 0)) Then
                OpenSignals()
                Return True
            End If
        Catch ex As AbandonedMutexException
            ' Eelmine Lehemeister lõppes ootamatult: lukk on nüüd selle protsessi oma.
            OpenSignals()
            Return True
        End Try
        ownMutex.Dispose()
        ownMutex = Nothing
        Return False
    End Function

    ' 1.44.3: äratus ("-ava") ja vastus ("-kuulen") luuakse kohe koos lukuga, mitte alles siis, kui põhiaken on valmis:
    ' teine klõps programmi käivitumise ajal jääb äratusena ootele ja aken tuleb ette kohe, kui see valmis saab.
    Private Shared wakeSignal As EventWaitHandle
    Private Shared heardSignal As EventWaitHandle
    Private Shared restoreQueuedAt As Long     ' 0 = ootel palvet ei ole; muidu Environment.TickCount64 palve hetkel

    Private Shared Sub OpenSignals()
        Try
            If wakeSignal Is Nothing Then wakeSignal = New EventWaitHandle(False, EventResetMode.AutoReset, BaseName & "-ava")
            If heardSignal Is Nothing Then heardSignal = New EventWaitHandle(False, EventResetMode.AutoReset, BaseName & "-kuulen")
        Catch ex As UnauthorizedAccessException
        End Try
    End Sub

    ''' <summary>Mida töötav Lehemeister äratusele vastas.</summary>
    Friend Enum WakeAnswer
        ''' <summary>Aken toodi ette (või programm alles käivitub ja toob akna ette, kui valmis saab).</summary>
        Answered
        ''' <summary>Töötav programm ei andnud 12 sekundi jooksul märku: hõivatud või kinni jäänud.</summary>
        Silent
        ''' <summary>Töötab vanem versioon (kuni 1.44.2), mis vastata ei oska: äratus saadeti, aga kas aken ette tuli, ei ole teada.</summary>
        Older
    End Enum

    ''' <summary>Palu juba töötaval Lehemeistril aken ette tuua ja oota tema vastust (1.44.3). Äratust korratakse sekundi tagant kuni 12 s:
    ''' üks kaotsi läinud äratus või paar sekundit hõivatud aken ei tähenda veel, et programm on kinni jäänud.</summary>
    Friend Shared Function WakeRunning() As WakeAnswer
        Dim heard As EventWaitHandle = Nothing
        Dim sent = False
        Try
            For attempt = 1 To 12
                If heard Is Nothing Then
                    Try
                        heard = EventWaitHandle.OpenExisting(BaseName & "-kuulen")
                        heard.WaitOne(0)     ' varasema käivituse ootajata jäänud vastus ei loe
                    Catch ex As WaitHandleCannotBeOpenedException
                    End Try
                End If
                Try
                    Using signal = EventWaitHandle.OpenExisting(BaseName & "-ava")
                        signal.Set()
                        sent = True
                    End Using
                Catch ex As WaitHandleCannotBeOpenedException
                End Try
                If heard Is Nothing Then
                    Thread.Sleep(1000)
                    ' 1.44.3 loob mõlemad sündmused korraga: kui äratus on kahel katsel olemas, aga vastust ei ole, töötab vanem versioon.
                    If sent AndAlso attempt >= 2 Then Exit For
                ElseIf heard.WaitOne(1000) Then
                    Return WakeAnswer.Answered
                End If
            Next
            ' Programm, mis käivitati alla minuti tagasi, alles avaneb (aeglane võrguketas, viirusetõrje): ootel äratus toob akna ette, kui see valmis saab.
            If StartedLately() Then Return WakeAnswer.Answered
            Return If(sent AndAlso heard Is Nothing, WakeAnswer.Older, WakeAnswer.Silent)
        Catch ex As UnauthorizedAccessException
            Return WakeAnswer.Answered
        Finally
            If heard IsNot Nothing Then heard.Dispose()
        End Try
    End Function

    ' Sama kasutaja seansi teised samanimelised protsessid (põhiprogramm ja tema abiprotsessid).
    Private Shared Function Others() As List(Of System.Diagnostics.Process)
        Dim found As New List(Of System.Diagnostics.Process)
        Using own = System.Diagnostics.Process.GetCurrentProcess()
            For Each other As System.Diagnostics.Process In System.Diagnostics.Process.GetProcessesByName(own.ProcessName)
                Dim keep = False
                Try
                    keep = other.Id <> own.Id AndAlso other.SessionId = own.SessionId
                Catch ex As InvalidOperationException
                Catch ex As System.ComponentModel.Win32Exception
                End Try
                If keep Then found.Add(other) Else other.Dispose()
            Next
        End Using
        Return found
    End Function

    ' Põhiprogramm on teistest samanimelistest vanim (abiprotsessid käivitab tema): kui ka vanim käivitati alla minuti tagasi, siis programm alles avaneb.
    Private Shared Function StartedLately() As Boolean
        Dim oldest = DateTime.MaxValue
        For Each other In Others()
            Try
                If other.StartTime < oldest Then oldest = other.StartTime
            Catch ex As InvalidOperationException
            Catch ex As System.ComponentModel.Win32Exception
                oldest = DateTime.MinValue     ' kõrgemate õigustega protsess: vanust ei näe, käivituvaks ei loeta
            Finally
                other.Dispose()
            End Try
        Next
        Return oldest <> DateTime.MaxValue AndAlso (DateTime.Now - oldest).TotalSeconds < 60
    End Function

    ' Üks äratus ja kuni 2 s ootust: kas töötav programm vastab praegu.
    Private Shared Function AnswersNow() As Boolean
        Try
            Using heard = EventWaitHandle.OpenExisting(BaseName & "-kuulen"), signal = EventWaitHandle.OpenExisting(BaseName & "-ava")
                heard.WaitOne(0)
                signal.Set()
                Return heard.WaitOne(2000)
            End Using
        Catch ex As WaitHandleCannotBeOpenedException
            Return False
        Catch ex As UnauthorizedAccessException
            Return False
        End Try
    End Function

    ''' <summary>1.44.3: töötav Lehemeister ei vastanud. Küsi kasutajalt ja tema loal sulge sama kasutaja teised Lehemeistri protsessid,
    ''' siis võta programmi lukk endale. True = see käivitus võib jätkata. Kui sulgeda ei õnnestu, öeldakse seda (ei lõpetata vaikselt).</summary>
    Friend Shared Function ReplaceStuck(answer As WakeAnswer) As Boolean
        If Claim(False) Then Return True     ' töötav programm lõppes ootamise ajal ise
        Dim question = If(answer = WakeAnswer.Older,
            "Lehemeistri vanem versioon juba töötab ja tema aken paluti ette tuua. Kui aken ette ei tulnud: kas sulgen töötava Lehemeistri ja käivitan uuesti? Salvestamata töö selles aknas läheb kaotsi.",
            "Lehemeister juba töötab, aga ei andnud 12 sekundi jooksul märku: programm on hõivatud (siis oota ja vasta Ei) või kinni jäänud. Kas sulgen töötava Lehemeistri ja käivitan uuesti? Salvestamata töö selles aknas läheb kaotsi.")
        If UiMessage.Show(question, "Lehemeister", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) <> DialogResult.Yes Then Return False
        ' Küsimus võis ekraanil seista kaua: kui hõivatud programm on vahepeal taastunud, tuleb tema aken ette ja midagi ei suleta.
        If answer = WakeAnswer.Silent AndAlso AnswersNow() Then Return False
        For Each other In Others()
            Try
                other.Kill()
                other.WaitForExit(8000)
            Catch ex As InvalidOperationException
                ' protsess lõppes vahepeal ise
            Catch ex As System.ComponentModel.Win32Exception
                ' kõrgemate õigustega protsess: seda ei saa sulgeda
            Finally
                other.Dispose()
            End Try
        Next
        If Claim(True) Then Return True
        UiMessage.Show("Töötavat Lehemeistrit ei õnnestunud sulgeda. Ava Tegumihaldur (Ctrl+Shift+Esc), lõpeta seal Lehemeister.exe ja käivita programm uuesti.",
                       "Lehemeister", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Return False
    End Function

    ''' <summary>Oota teise käivituse palvet ja too aken ette (taustalõim, aken akna lõimel).</summary>
    Friend Shared Sub Listen(window As Form, restore As Action)
        OpenSignals()
        Dim signal = wakeSignal
        Dim heard = heardSignal
        If signal Is Nothing Then Return
        Dim listener As New Thread(Sub()
                                       Try
                                           Do
                                               signal.WaitOne()
                                               ' Äratus tuli enne, kui aken valmis sai: oota akent, ära viska palvet minema.
                                               While Not window.IsDisposed AndAlso Not window.IsHandleCreated
                                                   Thread.Sleep(200)
                                               End While
                                               If window.IsDisposed Then Exit Do
                                               ' Kordusäratused ei kuhju: kui eelmine palve ootab veel akna lõime järel, piisab sellest ühest.
                                               ' Üle 15 s vana ootel palve ei loe (kui see mingil põhjusel ei jooksnudki, ei jää programm äratustele kurdiks).
                                               Dim queuedAt = Interlocked.Read(restoreQueuedAt)
                                               If queuedAt <> 0 AndAlso Environment.TickCount64 - queuedAt < 15000 Then Continue Do
                                               Interlocked.Exchange(restoreQueuedAt, Environment.TickCount64)
                                               Try
                                                   window.BeginInvoke(Sub()
                                                                          Try
                                                                              Interlocked.Exchange(restoreQueuedAt, 0)
                                                                              restore()
                                                                          Finally
                                                                              ' Vastus teisele käivitusele, et akna lõim töötab ja aken toodi ette.
                                                                              If heard IsNot Nothing Then heard.Set()
                                                                          End Try
                                                                      End Sub)
                                               Catch ex As InvalidOperationException
                                                   Interlocked.Exchange(restoreQueuedAt, 0)
                                                   ' Aken sulgeb oma akent: järgmine palve proovib uuesti.
                                               End Try
                                           Loop
                                       Catch ex As ObjectDisposedException
                                           ' programm lõpetab (ootel lõim ise jääb protsessi lõpuni ootama – taustalõim, kahju ei ole)
                                       End Try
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
        ' Sündmused suletakse koos lukuga: uuenduse järel käivituv programm ei tohi leida eelmise omi.
        If wakeSignal IsNot Nothing Then wakeSignal.Dispose()
        If heardSignal IsNot Nothing Then heardSignal.Dispose()
        wakeSignal = Nothing
        heardSignal = Nothing
    End Sub
End Class
