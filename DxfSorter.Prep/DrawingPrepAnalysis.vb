Imports System.Globalization
Imports System.IO
Imports System.Runtime.CompilerServices
Imports System.Text.Json
Imports System.Threading
Imports System.Threading.Tasks
Imports FinestSteelCalculator.App.Wpf
Imports FinestSteelCalculator.App.Wpf.Services

' Calculaatori 2.7.27 puhastaja analüüs (C# teek DrawingPrep, vt DrawingPrep/SOURCE.md) korrastaja jaoks.
' Ainus koht, kus VB kutsub teeki: analüüs tehakse algfailil ega muuda ühtegi väljundit.
Public Class DrawingPrepResult
    Public Property SourcePath As String = ""
    ''' <summary>Ok, Check, Assumed, Conflict, Unknown (teegi DwgScaleState); NotApplicable (PDF/STEP/IGES) või Error.</summary>
    Public Property ScaleState As String = "Unknown"
    Public Property Scale As Double?
    Public Property Evidence As Integer
    Public Property SheetFrame As Boolean
    Public Property TitleBlocks As Integer
    ''' <summary>Sarnaste mõõdetud vaadete arv; 0 = üks selge põhivaade.</summary>
    Public Property ViewCandidates As Integer
    Public Property Warnings As IReadOnlyList(Of String) = Array.Empty(Of String)()
    Public Property ErrorText As String
    ''' <summary>Ootamatu vea täisjälg (tüüp, teade, sisemised erindid, veajälg) logi jaoks; tabelisse ja aruandesse ei lähe. Ajapiiri korral Nothing.</summary>
    Public Property ErrorDetail As String
    ''' <summary>Analüüs katkestati ajapiiri tõttu (ScaleState = Error ja ErrorText on ajapiiri põhjus); tabelis kuvatakse see eraldi reana, kasutaja katkestus ei jõua siia (väljub erindina).</summary>
    Public Property TimedOut As Boolean
    ''' <summary>Algfaili suurus ja muutmisaeg analüüsi alguses (-1 = faili ei olnud); IsCurrent võrdleb neid kettal olevaga.</summary>
    Public Property SourceLength As Long = -1
    Public Property SourceWriteTimeUtc As DateTime

    ''' <summary>Kas algfail on kettal sama (suurus ja muutmisaeg) mis analüüsi ajal. Puhastaja analüüsib muutunud, kadunud või loetamatu faili uuesti.</summary>
    Public Function IsCurrent() As Boolean
        If SourceLength < 0 OrElse String.IsNullOrWhiteSpace(SourcePath) Then Return False
        Try
            Dim info As New FileInfo(SourcePath)
            Return info.Exists AndAlso info.Length = SourceLength AndAlso info.LastWriteTimeUtc = SourceWriteTimeUtc
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            Return False
        End Try
    End Function

    Private ReadOnly Property Analysed As Boolean
        Get
            Return ScaleState <> "NotApplicable" AndAlso ScaleState <> "Error"
        End Get
    End Property

    Private Function Factor() As String
        Return If(Scale.HasValue, Scale.Value.ToString("0.###", CultureInfo.GetCultureInfo("et-EE")), "?")
    End Function

    Public ReadOnly Property ScaleText As String
        Get
            Select Case ScaleState
                Case "NotApplicable" : Return "—"
                Case "Error" : Return If(TimedOut, "analüüs katkestati (ajapiir)", "analüüs ebaõnnestus")
                Case "Ok" : Return "✔ ×" & Factor()
                Case "Assumed" : Return "⚠ ×1 eeldatud"
                Case "Check" : Return "⚠ kontrolli" & If(Scale.HasValue, " ×" & Factor(), "")
                Case "Conflict" : Return "✖ vastuolu"
                Case Else : Return "✖ teadmata"
            End Select
        End Get
    End Property

    Public ReadOnly Property SheetText As String
        Get
            If Not Analysed Then Return "—"
            Dim parts As New List(Of String)
            If SheetFrame Then parts.Add("raam")
            If TitleBlocks = 1 Then parts.Add("1 kirjanurk")
            If TitleBlocks > 1 Then parts.Add(TitleBlocks.ToString(CultureInfo.InvariantCulture) & " kirjanurka")
            parts.Add(If(ViewCandidates > 1, ViewCandidates.ToString(CultureInfo.InvariantCulture) & " sarnast vaadet – vali vaade", "1 vaade"))
            Return String.Join(", ", parts)
        End Get
    End Property

    ''' <summary>Mõõtkava olek lauses sõnadega (hoiatuse tekstis ei ole kuvasümboleid ✔/⚠/✖, mis on mõeldud ainult tabeli veerule).</summary>
    Private Function ScaleSentence() As String
        Select Case ScaleState
            Case "Ok" : Return "Mõõdud näitavad mõõtkava ×" & Factor() & "."
            Case "Assumed" : Return "Joonise mõõtkava ×1 on eeldatud."
            Case "Check" : Return "Joonise mõõtkava vajab kontrolli" & If(Scale.HasValue, " (×" & Factor() & ")", "") & "."
            Case "Conflict" : Return "Joonise mõõtkava on vastuolus."
            Case Else : Return "Joonise mõõtkava on teadmata."
        End Select
    End Function

    ''' <summary>Hoiatus, kui mõõtude eemaldamine kaotaks Calculaatori jaoks mõõtkava või vaate tõendi; Nothing, kui kaotada pole midagi.</summary>
    Public Function DimensionRemovalWarning() As String
        If Not Analysed Then Return Nothing
        If ViewCandidates > 1 Then Return $"Joonisel on {ViewCandidates} sarnast mõõdetud vaadet. Mõõtude eemaldamisel ei saa vaadet hiljem mõõtude järgi valida; Calculaatori jaoks kasuta algfaili või jäta mõõdud alles."
        If Evidence <= 0 Then Return Nothing
        If ScaleState = "Ok" AndAlso Scale.HasValue AndAlso Math.Abs(Scale.Value - 1) < 0.000001 Then Return Nothing
        Return ScaleSentence() & " Mõõtude eemaldamisel kaob mõõtkava tõend ja Calculaator loeb joonise mõõtkavas 1:1; kasuta Calculaatori jaoks algfaili või jäta mõõdud alles."
    End Function

    ''' <summary>Hoiatus tabeli real: ainult siis, kui rida on kasutatav (alles jääb geomeetriat), "Eemalda mõõdud" on sees ja see plaan eemaldab tegelikult mõõte.</summary>
    Public Function RowDimensionWarning(keptCount As Integer, removeDimensions As Boolean, removedDimensions As Integer) As String
        If keptCount <= 0 OrElse Not removeDimensions OrElse removedDimensions <= 0 Then Return Nothing
        Return DimensionRemovalWarning()
    End Function

    Public Function ToReport() As Dictionary(Of String, Object)
        Dim report As New Dictionary(Of String, Object) From {
            {"library", "DrawingPrep"},
            {"library_source_commit", DrawingPrepAnalysis.SourceCommit},
            {"scale_state", ScaleState},
            {"scale", Scale},
            {"scale_evidence_count", Evidence},
            {"sheet_frame", SheetFrame},
            {"title_blocks", TitleBlocks},
            {"view_candidates", ViewCandidates},
            {"warnings", Warnings}
        }
        If ErrorText IsNot Nothing Then report("error") = ErrorText
        Return report
    End Function
End Class

Public NotInheritable Class DrawingPrepAnalysis
    Public Const SourceCommit As String = "bb7107b"
    Public Shared ReadOnly DefaultTimeout As TimeSpan = TimeSpan.FromMinutes(3)
    Private Shared ReadOnly MaxTimeout As TimeSpan = TimeSpan.FromHours(24)

    Private Sub New()
    End Sub

    ''' <summary>Teegi logiread (kategooria, teade); korrastajas suunatakse Diagnostics-isse. Kui teek ei laadi, ei viska (logi läbiviiku siis pole).</summary>
    Public Shared Property LogSink As Action(Of String, String)
        Get
            Try
                Return LibrarySink()
            Catch ex As Exception When IsLibraryLoadFailure(ex)
                Return Nothing
            End Try
        End Get
        Set(value As Action(Of String, String))
            Try
                SetLibrarySink(value)
            Catch ex As Exception When IsLibraryLoadFailure(ex)
            End Try
        End Set
    End Property

    ' Teegi tüübid on ainult nendes meetodites (NoInlining): kui DrawingPrep.Core.dll või selle sõltuvus ei laadi, tuleb viga kutsel ja selle saab kinni püüda.
    <MethodImpl(MethodImplOptions.NoInlining)>
    Private Shared Function LibrarySink() As Action(Of String, String)
        Return AppLogger.Sink
    End Function

    <MethodImpl(MethodImplOptions.NoInlining)>
    Private Shared Sub SetLibrarySink(value As Action(Of String, String))
        AppLogger.Sink = value
    End Sub

    Private Shared Function IsLibraryLoadFailure(ex As Exception) As Boolean
        Return TypeOf ex Is FileNotFoundException OrElse TypeOf ex Is FileLoadException OrElse TypeOf ex Is BadImageFormatException OrElse TypeOf ex Is TypeLoadException OrElse TypeOf ex Is MissingMethodException
    End Function

    Public Shared Function IsAnalyzable(path As String) As Boolean
        If String.IsNullOrWhiteSpace(path) Then Return False
        Dim extension = IO.Path.GetExtension(path)
        Return extension.Equals(".dxf", StringComparison.OrdinalIgnoreCase) OrElse extension.Equals(".dwg", StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>Kasutatav ajapiir: puuduv, null, negatiivne või lõpmatu ajapiir tähendab vaikimisi ajapiiri, liiga pikk piiratakse ööpäevaga (CancelAfter ei võta rohkem).</summary>
    Public Shared Function EffectiveTimeout(timeout As TimeSpan?) As TimeSpan
        If Not timeout.HasValue OrElse timeout.Value <= TimeSpan.Zero Then Return DefaultTimeout
        Return If(timeout.Value > MaxTimeout, MaxTimeout, timeout.Value)
    End Function

    ''' <summary>Ajapiir sõnades: täisminutid minutites, muu alla minuti sekundites ("30 s"), alla sekundi millisekundites.</summary>
    Public Shared Function TimeoutText(limit As TimeSpan) As String
        If limit >= TimeSpan.FromMinutes(1) AndAlso limit.Ticks Mod TimeSpan.TicksPerMinute = 0 Then Return CLng(limit.TotalMinutes).ToString(CultureInfo.InvariantCulture) & " min"
        If limit >= TimeSpan.FromSeconds(1) Then Return CLng(Math.Ceiling(limit.TotalSeconds)).ToString(CultureInfo.InvariantCulture) & " s"
        Return Math.Max(1L, CLng(Math.Ceiling(limit.TotalMilliseconds))).ToString(CultureInfo.InvariantCulture) & " ms"
    End Function

    ''' <summary>Analüüsib algfaili (DXF/DWG) Calculaatori puhastajaga. Ei viska erindit (v.a kasutaja katkestus): vea korral ScaleState = "Error" (lühike põhjus ErrorText-is, täisjälg ErrorDetail-is ja LogSink-is); tühi tee on samuti Error.
    ''' Ajapiiri korral lõpetab kutsuja ootamise kohe, sest lugejad (netDxf, ACadSharp) tühistust ei kontrolli: mahajäetud töö jookseb taustal lõpuni, selle viga jälgitakse ja ajutine kaust koristatakse alles pärast selle lõppu.</summary>
    Public Shared Function Analyze(path As String, Optional timeout As TimeSpan? = Nothing, Optional cancel As CancellationToken = Nothing) As DrawingPrepResult
        ' Algfaili tempel enne analüüsi: kui fail analüüsi ajal muutub, on tulemus järgmisel korral aegunud (IsCurrent).
        Dim length = -1L, written As DateTime
        Try
            Dim info As New FileInfo(path)
            If info.Exists Then length = info.Length : written = info.LastWriteTimeUtc
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
        End Try
        Dim result As DrawingPrepResult
        If Not String.IsNullOrWhiteSpace(path) AndAlso Not IsAnalyzable(path) Then
            result = New DrawingPrepResult With {.SourcePath = path, .ScaleState = "NotApplicable"}
        Else
            Try
                result = AnalyzeWithLibrary(path, timeout, cancel)
            Catch ex As Exception When IsLibraryLoadFailure(ex)
                ' Puhastaja vorm ei tohi kukkuda: rida ütleb põhjuse, puhastus jätkub.
                result = New DrawingPrepResult With {.SourcePath = If(path, ""), .ScaleState = "Error", .ErrorText = "DrawingPrep teek ei laadinud: " & ex.Message, .ErrorDetail = ex.ToString()}
            End Try
        End If
        result.SourceLength = length : result.SourceWriteTimeUtc = written
        Return result
    End Function

    <MethodImpl(MethodImplOptions.NoInlining)>
    Private Shared Function AnalyzeWithLibrary(path As String, timeout As TimeSpan?, cancel As CancellationToken) As DrawingPrepResult
        If String.IsNullOrWhiteSpace(path) Then
            AppLogger.Log("Puhastaja", "analüüs: faili tee puudub")
            Return New DrawingPrepResult With {.SourcePath = "", .ScaleState = "Error", .ErrorText = "faili tee puudub"}
        End If
        Dim limitTime = EffectiveTimeout(timeout)
        Dim workspace = IO.Path.Combine(IO.Path.GetTempPath(), "DxfSorter-DrawingPrep", Guid.NewGuid().ToString("N"))
        Dim work As Task(Of PreparedDrawing) = Nothing
        Using limit = CancellationTokenSource.CreateLinkedTokenSource(cancel)
            Try
                ' Poolik DXF võib teegi netDxf-i lugemise lõputuks teha (see ei kontrolli tühistust): eelkontroll keeldub kohe. Eelkontroll on
                ' lineaarne ega hangu, seepärast käivitub ajapiiri kell alles pärast seda; muidu kulutaks ta ajapiiri ära ja mahajäetud töö jääks käivitamata.
                If IO.Path.GetExtension(path).Equals(".dxf", StringComparison.OrdinalIgnoreCase) Then DxfStructureCheck.VerifyFile(path)
                ' Alla millisekundi pikkune ajapiir on kohe läbi (CancelAfter(0) oleks ajastatud, mitte kohene).
                If limitTime < TimeSpan.FromMilliseconds(1) Then limit.Cancel() Else limit.CancelAfter(limitTime)
                Dim request As New Dictionary(Of String, Object) From {{"input", path}, {"layers", ""}, {"join_tolerance", 0.1}}
                work = DrawingPreparationService.AnalyzeAsync(request, workspace, limit.Token)
                ' WaitAsync lõpetab ootamise ajapiiril ja katkestusel ka siis, kui lugeja ise tühistust ei kontrolli.
                Dim drawing = work.WaitAsync(limit.Token).GetAwaiter().GetResult()
                Return FromDrawing(path, drawing)
            Catch ex As OperationCanceledException When Not cancel.IsCancellationRequested
                Dim reason = "analüüs katkestati (ajapiir " & TimeoutText(limitTime) & ")"
                AppLogger.Log("Puhastaja", IO.Path.GetFileName(path) & ": " & reason)
                Return New DrawingPrepResult With {.SourcePath = path, .ScaleState = "Error", .ErrorText = reason, .TimedOut = True}
            Catch ex As Exception When TypeOf ex IsNot OperationCanceledException
                ' Tabelisse läheb ainult lühike põhjus; tüüp, sisemised erindid ja veajälg jäävad logisse (ja ErrorDetail-i), muidu ei saa kliendijoonise ootamatut viga diagnoosida.
                Dim detail = ex.ToString()
                AppLogger.LogException("Puhastaja", ex, IO.Path.GetFileName(path))
                AppLogger.Log("Puhastaja", IO.Path.GetFileName(path) & ": veajälg" & Environment.NewLine & detail)
                Return New DrawingPrepResult With {.SourcePath = path, .ScaleState = "Error", .ErrorText = ex.Message, .ErrorDetail = detail}
            Finally
                Release(work, workspace)
            End Try
        End Using
    End Function

    ''' <summary>Koristab ajutise kausta. Lõpetanud töö korral kohe; pooleli (mahajäetud) töö korral alles pärast selle lõppu, sest see võib veel kausta kirjutada.
    ''' Mahajäetud töö viga loetakse välja, et see ei jääks jälgimata (UnobservedTaskException), nagu DwgConversionService teeb.</summary>
    Private Shared Sub Release(work As Task, workspace As String)
        If work Is Nothing OrElse work.IsCompleted Then
            Observe(work)
            DeleteWorkspace(workspace)
            Return
        End If
        work.ContinueWith(Sub(finished As Task)
                              Observe(finished)
                              DeleteWorkspace(workspace)
                          End Sub, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default)
    End Sub

    Private Shared Sub Observe(work As Task)
        If work IsNot Nothing AndAlso work.IsFaulted Then GC.KeepAlive(work.Exception)
    End Sub

    Private Shared Sub DeleteWorkspace(workspace As String)
        Try
            If Directory.Exists(workspace) Then Directory.Delete(workspace, True)
        Catch ex As IOException
        Catch ex As UnauthorizedAccessException
        End Try
    End Sub

    Private Shared Function FromDrawing(path As String, drawing As PreparedDrawing) As DrawingPrepResult
        Dim warnings As New List(Of String)
        Dim stored As JsonElement
        If drawing.Stats.TryGetValue("warnings", stored) AndAlso stored.ValueKind = JsonValueKind.Array Then
            warnings.AddRange(stored.EnumerateArray().Select(Function(w) w.GetString()).Where(Function(w) Not String.IsNullOrWhiteSpace(w)))
        End If
        Dim decision = drawing.Scale
        ' Mõõtkava põhjused (Check/Conflict/Unknown) aruandesse; sama tekst ei kordu.
        If decision IsNot Nothing Then
            For Each reason In decision.Warnings
                If Not String.IsNullOrWhiteSpace(reason) AndAlso Not warnings.Contains(reason, StringComparer.Ordinal) Then warnings.Add(reason)
            Next
        End If
        ' Aruande mõõtkava on see, mida tabel näitab: eeldatud korral ×1 (EffectiveScale), teadmata ja vastuolu korral puudub.
        Dim effective = If(decision Is Nothing, 0.0, decision.EffectiveScale)
        Dim result = New DrawingPrepResult With {
            .SourcePath = path,
            .ScaleState = If(decision Is Nothing, "Unknown", decision.State.ToString()),
            .Scale = If(effective > 0, CType(effective, Double?), Nothing),
            .Evidence = If(decision Is Nothing, 0, decision.Evidence),
            .SheetFrame = drawing.Sheet.HasValue,
            .TitleBlocks = drawing.TitleBlocks.Count,
            .ViewCandidates = drawing.ViewCandidates.Count,
            .Warnings = warnings
        }
        ' Lõikedetaili (E3a) andmed: DrawingPrepViews.vb.
        AddCutData(result, drawing)
        Return result
    End Function
End Class
