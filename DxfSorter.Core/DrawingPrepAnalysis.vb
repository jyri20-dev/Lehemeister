Imports System.Globalization
Imports System.IO
Imports System.Text.Json
Imports System.Threading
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

    ''' <summary>Hoiatus, kui mõõtude eemaldamine kaotaks Calculaatori jaoks mõõtkava või vaate tõendi; Nothing, kui kaotada pole midagi.</summary>
    Public Function DimensionRemovalWarning() As String
        If Not Analysed Then Return Nothing
        If ViewCandidates > 1 Then Return $"Joonisel on {ViewCandidates} sarnast mõõdetud vaadet. Mõõtude eemaldamisel ei saa vaadet hiljem mõõtude järgi valida; Calculaatori jaoks kasuta algfaili või jäta mõõdud alles."
        If Evidence <= 0 Then Return Nothing
        If ScaleState = "Ok" AndAlso Scale.HasValue AndAlso Math.Abs(Scale.Value - 1) < 0.000001 Then Return Nothing
        Return $"Mõõdud näitavad mõõtkava {ScaleText}. Mõõtude eemaldamisel kaob see tõend ja Calculaator loeb joonise mõõtkavas 1:1; kasuta Calculaatori jaoks algfaili või jäta mõõdud alles."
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

    Private Sub New()
    End Sub

    ''' <summary>Teegi logiread (kategooria, teade); korrastajas suunatakse Diagnostics-isse.</summary>
    Public Shared Property LogSink As Action(Of String, String)
        Get
            Return AppLogger.Sink
        End Get
        Set(value As Action(Of String, String))
            AppLogger.Sink = value
        End Set
    End Property

    Public Shared Function IsAnalyzable(path As String) As Boolean
        Dim extension = IO.Path.GetExtension(path)
        Return extension.Equals(".dxf", StringComparison.OrdinalIgnoreCase) OrElse extension.Equals(".dwg", StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>Analüüsib algfaili (DXF/DWG) Calculaatori puhastajaga. Ei viska erindit (v.a kasutaja katkestus): vea korral ScaleState = "Error" (lühike põhjus ErrorText-is, täisjälg ErrorDetail-is ja LogSink-is).</summary>
    Public Shared Function Analyze(path As String, Optional timeout As TimeSpan? = Nothing, Optional cancel As CancellationToken = Nothing) As DrawingPrepResult
        If Not IsAnalyzable(path) Then Return New DrawingPrepResult With {.SourcePath = path, .ScaleState = "NotApplicable"}
        Dim workspace = IO.Path.Combine(IO.Path.GetTempPath(), "DxfSorter-DrawingPrep", Guid.NewGuid().ToString("N"))
        Using limit = CancellationTokenSource.CreateLinkedTokenSource(cancel)
            limit.CancelAfter(If(timeout, DefaultTimeout))
            Try
                Dim request As New Dictionary(Of String, Object) From {{"input", path}, {"layers", ""}, {"join_tolerance", 0.1}}
                Dim drawing = DrawingPreparationService.AnalyzeAsync(request, workspace, limit.Token).GetAwaiter().GetResult()
                Return FromDrawing(path, drawing)
            Catch ex As OperationCanceledException When Not cancel.IsCancellationRequested
                Dim reason = "analüüs katkestati (ajapiir " & CInt(If(timeout, DefaultTimeout).TotalMinutes).ToString(CultureInfo.InvariantCulture) & " min)"
                AppLogger.Log("Puhastaja", IO.Path.GetFileName(path) & ": " & reason)
                Return New DrawingPrepResult With {.SourcePath = path, .ScaleState = "Error", .ErrorText = reason, .TimedOut = True}
            Catch ex As Exception When TypeOf ex IsNot OperationCanceledException
                ' Tabelisse läheb ainult lühike põhjus; tüüp, sisemised erindid ja veajälg jäävad logisse (ja ErrorDetail-i), muidu ei saa kliendijoonise ootamatut viga diagnoosida.
                Dim detail = ex.ToString()
                AppLogger.LogException("Puhastaja", ex, IO.Path.GetFileName(path))
                AppLogger.Log("Puhastaja", IO.Path.GetFileName(path) & ": veajälg" & Environment.NewLine & detail)
                Return New DrawingPrepResult With {.SourcePath = path, .ScaleState = "Error", .ErrorText = ex.Message, .ErrorDetail = detail}
            Finally
                Try
                    If Directory.Exists(workspace) Then Directory.Delete(workspace, True)
                Catch ex As IOException
                Catch ex As UnauthorizedAccessException
                End Try
            End Try
        End Using
    End Function

    Private Shared Function FromDrawing(path As String, drawing As PreparedDrawing) As DrawingPrepResult
        Dim warnings As New List(Of String)
        Dim stored As JsonElement
        If drawing.Stats.TryGetValue("warnings", stored) AndAlso stored.ValueKind = JsonValueKind.Array Then
            warnings.AddRange(stored.EnumerateArray().Select(Function(w) w.GetString()).Where(Function(w) Not String.IsNullOrWhiteSpace(w)))
        End If
        Dim decision = drawing.Scale
        Return New DrawingPrepResult With {
            .SourcePath = path,
            .ScaleState = If(decision Is Nothing, "Unknown", decision.State.ToString()),
            .Scale = decision?.Scale,
            .Evidence = If(decision Is Nothing, 0, decision.Evidence),
            .SheetFrame = drawing.Sheet.HasValue,
            .TitleBlocks = drawing.TitleBlocks.Count,
            .ViewCandidates = drawing.ViewCandidates.Count,
            .Warnings = warnings
        }
    End Function
End Class
