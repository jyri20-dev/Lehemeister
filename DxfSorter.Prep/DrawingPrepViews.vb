Imports System.Runtime.CompilerServices
Imports System.Text.Json
Imports FinestSteelCalculator.App.Wpf.Services
Imports FinestSteelCalculator.Core.Geometry
Imports netDxf

' Lõikedetaili (E3a) andmed DrawingPrep analüüsist: kontuurid, sarnased vaated, mõõtkava otsuse üksikasjad ja operaatori vaate valik.
' Teegi tüübid on ainult NoInlining-meetodites (nagu DrawingPrepAnalysis.vb-s): kui DrawingPrep.Core.dll ei laadi, peab puhastaja töötama.
Public NotInheritable Class PrepContour
    Public Property Id As Integer
    Public Property Selected As Boolean
    Public Property Area As Double
    ' Tipud joonisühikutes (kaared ja ringid on teegis tükeldatud kõõluveaga kuni 0,02).
    Public Property Points As IReadOnlyList(Of Vector2) = Array.Empty(Of Vector2)()
End Class

' Üks sarnastest mõõdetud vaadetest (Calculaatori ViewCandidate): lugemisjärjekorras, mida valik tähendaks.
Public NotInheritable Class PrepView
    Public Property Index As Integer
    Public Property ContourId As Integer
    Public Property SelectedIds As IReadOnlyList(Of Integer) = Array.Empty(Of Integer)()
    Public Property Holes As Integer
    Public Property Dimensions As Integer
    Public Property DrawnWidth As Double
    Public Property DrawnHeight As Double
    Public Property Recommended As Boolean
    ' Päris suurus ÷ joonistatud suurus selle vaate enda mõõtudest; 0 = teadmata, vastuolus või ainult eeldatud.
    Public Property ScaleFactor As Double
    ' Vaatel pole mõõte: ×1 tuleb ainult faili ühikust.
    Public Property ScaleAssumed As Boolean
    ' "150 × 45", "eeldatud 150 × 45" või "? (joonistatud …)".
    Public Property SizeText As String = ""
    ' Lause: "päris 150 × 45 mm, mõõtkava ×1" jne.
    Public Property SizeSentence As String = ""
    Public Property ScaleMessage As String = ""
End Class

Partial Public Class DrawingPrepResult
    Public Property Contours As IReadOnlyList(Of PrepContour) = Array.Empty(Of PrepContour)()
    Public Property Views As IReadOnlyList(Of PrepView) = Array.Empty(Of PrepView)()
    ' Views-i indeks, mille kontuurid on valitud; -1 = vaateid pole.
    Public Property ActiveView As Integer = -1
    Public Property ViewChosenByOperator As Boolean
    ' Mõõtkava otsus olemas (joonisel on mõõdud või ühik); False = vihjeteta joonis (Fallback*).
    Public Property HasScaleDecision As Boolean
    ' Päris laiuse võib mõõtkavast täita (ühik mm või mõõdud annavad päris suuruse).
    Public Property FillsRealSize As Boolean
    Public Property ScaleMessage As String = ""
    Public Property ScaleNotes As IReadOnlyList(Of String) = Array.Empty(Of String)()
    Public Property UnitsKnown As Boolean
    Public Property FrameRemoved As Boolean
    Public Property MainViewWarning As String = ""
    Public Property MainViewChoice As String = ""
    ' Vihjeteta joonisel vanema analüüsi mõõtkava (stats dimension_scale), vastuolu ja teade.
    Public Property FallbackScale As Double?
    Public Property FallbackConflict As Boolean
    Public Property FallbackMessage As String = ""
    ' Valitud kontuuridest tekkivate detailide arv (Calculaatori DrawingContours.MakeParts) ja valiku viga (nt lõikuvad kontuurid); Nothing = korras.
    Public Property PartCount As Integer
    Public Property SelectionProblem As String
    ' Teegi PreparedDrawing (vaate valikuks). Object, et selle klassi laadimine ei vajaks teeki.
    Friend Property Drawing As Object

    ' Joonisel on mitu sarnast vaadet ja keegi pole valinud: faili ei saa kasutada.
    Public ReadOnly Property ViewChoiceOpen As Boolean
        Get
            Return Views.Count > 1 AndAlso Not ViewChosenByOperator
        End Get
    End Property

    Public ReadOnly Property SelectedRings As IReadOnlyList(Of IReadOnlyList(Of Vector2))
        Get
            Return Contours.Where(Function(c) c.Selected).Select(Function(c) c.Points).ToList()
        End Get
    End Property
End Class

Partial Public NotInheritable Class DrawingPrepAnalysis
    ''' <summary>Operaatori valik sarnaste vaadete vahel (Calculaatori DrawingContourSelection.ChooseView): valitud vaate kontuurid, mõõtkava
    ''' selle vaate mõõtudest. Tagastab uue tulemuse (sama algfail ja tempel); vana tulemus ei ole pärast seda enam kehtiv (teegi joonis on sama).</summary>
    Public Shared Function ChooseView(result As DrawingPrepResult, index As Integer) As DrawingPrepResult
        If result Is Nothing OrElse result.Drawing Is Nothing Then Throw New InvalidOperationException("Vaate valikuks puudub analüüsi tulemus.")
        If index < 0 OrElse index >= result.Views.Count Then Throw New ArgumentOutOfRangeException(NameOf(index), "Sellist vaadet ei ole.")
        Dim chosen = ChooseWithLibrary(result.Drawing, index, result.SourcePath)
        chosen.SourceLength = result.SourceLength
        chosen.SourceWriteTimeUtc = result.SourceWriteTimeUtc
        Return chosen
    End Function

    <MethodImpl(MethodImplOptions.NoInlining)>
    Private Shared Function ChooseWithLibrary(drawing As Object, index As Integer, path As String) As DrawingPrepResult
        Dim prepared = DirectCast(drawing, PreparedDrawing)
        If Not DrawingContourSelection.ChooseView(prepared, index) Then Throw New ArgumentOutOfRangeException(NameOf(index), "Sellist vaadet ei ole.")
        Return FromDrawing(path, prepared)
    End Function

    <MethodImpl(MethodImplOptions.NoInlining)>
    Private Shared Sub AddCutData(result As DrawingPrepResult, drawing As PreparedDrawing)
        Dim stats = drawing.Stats
        result.Drawing = drawing
        result.Contours = drawing.Contours.Select(Function(c) New PrepContour With {.Id = c.Id, .Selected = c.Selected, .Area = c.Area, .Points = c.Points.Select(Function(p) New Vector2(p.X, p.Y)).ToList()}).ToList()
        result.Views = drawing.ViewCandidates.Select(Function(v) New PrepView With {
            .Index = v.Index, .ContourId = v.ContourId, .SelectedIds = v.SelectedIds.ToList(), .Holes = v.Holes, .Dimensions = v.Dimensions,
            .DrawnWidth = v.DrawnWidth, .DrawnHeight = v.DrawnHeight, .Recommended = v.Recommended, .ScaleFactor = v.ScaleFactor,
            .ScaleAssumed = v.ScaleAssumed, .SizeText = v.SizeText, .SizeSentence = v.SizeSentence, .ScaleMessage = If(v.Scale?.Message, "")}).ToList()
        result.ActiveView = drawing.ActiveView
        result.ViewChosenByOperator = drawing.ViewChosenByOperator
        Dim decision = drawing.Scale
        result.HasScaleDecision = decision IsNot Nothing
        result.FillsRealSize = decision IsNot Nothing AndAlso decision.FillsRealSize
        result.ScaleMessage = If(decision?.Message, "")
        result.ScaleNotes = If(decision Is Nothing, New List(Of String), decision.Notes.ToList())
        result.UnitsKnown = Flag(stats, "units_known")
        result.FrameRemoved = stats.ContainsKey("frame_removed")
        result.MainViewWarning = Text(stats, "main_view_warning")
        result.MainViewChoice = Text(stats, "main_view_choice")
        If decision Is Nothing Then
            Dim value As JsonElement, number As Double
            If stats.TryGetValue("dimension_scale", value) AndAlso value.ValueKind = JsonValueKind.Number AndAlso value.TryGetDouble(number) Then result.FallbackScale = number
            result.FallbackConflict = Flag(stats, "dimension_scale_conflict")
            result.FallbackMessage = Text(stats, "dimension_scale_message")
        End If
        Dim selected = drawing.Contours.Where(Function(c) c.Selected AndAlso c.Points.Count >= 3).ToList()
        If selected.Count = 0 Then
            result.SelectionProblem = "Valitud kontuure ei ole."
            Return
        End If
        Dim width = selected.Max(Function(c) c.Points.Max(Function(p) p.X)) - selected.Min(Function(c) c.Points.Min(Function(p) p.X))
        Try
            result.PartCount = DrawingContours.MakeParts(selected.Select(Function(c) c.Points), Math.Max(width, 0.001), "detail").Count
        Catch ex As ArgumentException
            result.SelectionProblem = ex.Message
        End Try
    End Sub

    Private Shared Function Flag(stats As Dictionary(Of String, JsonElement), key As String) As Boolean
        Dim value As JsonElement
        Return stats.TryGetValue(key, value) AndAlso value.ValueKind = JsonValueKind.True
    End Function

    Private Shared Function Text(stats As Dictionary(Of String, JsonElement), key As String) As String
        Dim value As JsonElement
        Return If(stats.TryGetValue(key, value) AndAlso value.ValueKind = JsonValueKind.String, If(value.GetString(), ""), "")
    End Function
End Class
