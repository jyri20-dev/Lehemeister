Imports System.Globalization
Imports System.IO

' Lõikedetaili tabeli rida (kavand §11.2 „Tabel (B)“): Calculaatori 2.7.27 BatchDrawingRow otsustusloogika ilma aknata.
' Olekud: roheline Ok (mõõtkava ja kontuurid sobivad, kinnita), kollane Warn (Check, Assumed, mitu detaili), punane Error (Conflict,
' Unknown, analüüsi või valiku viga, tegelik laius puudub ka siis, kui mõõtkava otsus on Ok või Check, valikust ei teki detaile), sinine Choose
' (mitu sarnast vaadet, vali vaade; sinine jääb siniseks ka laiuseta).
' „Märgi kõik kasutatavad“ märgib ainult rohelised read (IsUsable). Kinnitamata rida ei ekspordita. Mõõtkava või tegeliku laiuse muutmine
' ja vaate valik tühistavad kinnituse; vaate valiku aken kinnitab rea uuesti ainult siis, kui rida on pärast valikut roheline (Calculaator).
Public Enum CutPartLevel
    Neutral
    Ok
    Warn
    [Error]
    Choose
End Enum

Public NotInheritable Class CutPartRow
    Private analysedStatus As String = ""
    Private analysedDetail As String = ""

    Public Sub New(sourcePath As String)
        Me.SourcePath = sourcePath
    End Sub

    Public ReadOnly Property SourcePath As String
    Public ReadOnly Property Name As String
        Get
            Return Path.GetFileName(SourcePath)
        End Get
    End Property
    Private _result As DrawingPrepResult
    Private _level As CutPartLevel
    Private _status As String = "Ootel"
    Private _detail As String = ""
    Private _sourceWidth As Double
    Private _sourceHeight As Double
    Private _realWidth As Double
    Private _reviewed As Boolean
    Private _scaleEdited As Boolean

    Public ReadOnly Property Result As DrawingPrepResult
        Get
            Return _result
        End Get
    End Property
    Public ReadOnly Property Level As CutPartLevel
        Get
            Return _level
        End Get
    End Property
    ' Tulemuse lause (tabelis) ja kõik põhjused (vihjes).
    Public ReadOnly Property Status As String
        Get
            Return _status
        End Get
    End Property
    Public ReadOnly Property Detail As String
        Get
            Return _detail
        End Get
    End Property
    ' Valitud kontuuride laius ja kõrgus joonisel (joonisühikud).
    Public ReadOnly Property SourceWidth As Double
        Get
            Return _sourceWidth
        End Get
    End Property
    Public ReadOnly Property SourceHeight As Double
        Get
            Return _sourceHeight
        End Get
    End Property
    ' Valitud kontuuride päris laius mm; 0 = puudub.
    Public ReadOnly Property RealWidth As Double
        Get
            Return _realWidth
        End Get
    End Property
    ' Kinnituse linnuke (TrySetReviewed, MarkUsable).
    Public ReadOnly Property Reviewed As Boolean
        Get
            Return _reviewed
        End Get
    End Property
    ' Operaator sisestas mõõtkava või tegeliku laiuse (rida „Mõõtkava käsitsi“).
    Public ReadOnly Property ScaleEdited As Boolean
        Get
            Return _scaleEdited
        End Get
    End Property

    ' Päris suurus ÷ joonistatud suurus (6 = joonis 1:6); 0, kui tegelik laius puudub.
    Public ReadOnly Property Scale As Double
        Get
            Return If(SourceWidth > 0 AndAlso RealWidth > 0, RealWidth / SourceWidth, 0)
        End Get
    End Property

    Public ReadOnly Property NeedsViewChoice As Boolean
        Get
            Return Result IsNot Nothing AndAlso Result.ViewChoiceOpen
        End Get
    End Property

    ' Mõõtkava teadmata või vastuolus ja operaator pole seda sisestanud: „Märgi kõik kasutatavad“ jätab rea märkimata.
    Public ReadOnly Property ScaleBlocked As Boolean
        Get
            Return Not ScaleEdited AndAlso Result IsNot Nothing AndAlso Result.HasScaleDecision AndAlso (Result.ScaleState = "Conflict" OrElse Result.ScaleState = "Unknown")
        End Get
    End Property

    ' Nõrk tõend (Check) või ainult eeldatud ×1 (Assumed): operaator märgib rea ise.
    Public ReadOnly Property NeedsLook As Boolean
        Get
            Return Not ScaleEdited AndAlso Result IsNot Nothing AndAlso Result.HasScaleDecision AndAlso (Result.ScaleState = "Check" OrElse Result.ScaleState = "Assumed")
        End Get
    End Property

    ' Rida saab eksportida: valitud kontuurid on detailideks sobivad, vaade on valitud ja tegelik laius on teada.
    Public ReadOnly Property CanExport As Boolean
        Get
            Return Result IsNot Nothing AndAlso Not NeedsViewChoice AndAlso Result.SelectionProblem Is Nothing AndAlso Result.PartCount > 0 AndAlso RealWidth > 0 AndAlso Double.IsFinite(RealWidth)
        End Get
    End Property

    ' Roheline ja eksporditav: ainult selliseid märgib „Märgi kõik kasutatavad“.
    Public ReadOnly Property IsUsable As Boolean
        Get
            Return Level = CutPartLevel.Ok AndAlso CanExport
        End Get
    End Property

    Private Shared Function Format(value As Double, pattern As String) As String
        Return If(value > 0 AndAlso Double.IsFinite(value), value.ToString(pattern, CultureInfo.InvariantCulture), "")
    End Function

    ' Lahtrite tekstid; vaate valikut ootav rida ei näita programmi oletust.
    Public ReadOnly Property SourceWidthText As String
        Get
            Return If(NeedsViewChoice, "", Format(SourceWidth, "0.###"))
        End Get
    End Property
    Public ReadOnly Property ScaleText As String
        Get
            Return If(NeedsViewChoice, "", Format(Scale, "0.####"))
        End Get
    End Property
    Public ReadOnly Property RealWidthText As String
        Get
            Return If(NeedsViewChoice, "", Format(RealWidth, "0.###"))
        End Get
    End Property
    Public ReadOnly Property SizeText As String
        Get
            If NeedsViewChoice Then Return "vali vaade"
            If SourceWidth <= 0 OrElse SourceHeight <= 0 Then Return ""
            Return If(Scale > 0, FormattableString.Invariant($"{SourceWidth * Scale:0.#} × {SourceHeight * Scale:0.#}"), FormattableString.Invariant($"? (joonistatud {SourceWidth:0.#} × {SourceHeight:0.#})"))
        End Get
    End Property

    ' Sümbol olekuveerus.
    Public ReadOnly Property LevelSymbol As String
        Get
            Select Case Level
                Case CutPartLevel.Ok : Return "✔"
                Case CutPartLevel.Warn : Return "⚠"
                Case CutPartLevel.Error : Return "✖"
                Case CutPartLevel.Choose : Return "⇄"
                Case Else : Return ""
            End Select
        End Get
    End Property

    ''' <summary>Analüüsi tulemus rea: valitud kontuuride suurus, mõõtkava, tegelik laius, olek ja põhjused (Calculaatori BatchDrawingRow.Compute).
    ''' Analüüsi viga ja PDF/STEP/IGES rida on punased. Kinnitus ja operaatori sisestus tühistatakse.</summary>
    Public Sub Assign(result As DrawingPrepResult)
        If result Is Nothing Then Throw New ArgumentNullException(NameOf(result))
        _result = result
        _reviewed = False : _scaleEdited = False
        _sourceWidth = 0 : _sourceHeight = 0 : _realWidth = 0
        analysedStatus = "" : analysedDetail = ""
        If result.ScaleState = "NotApplicable" Then
            SetFailure("Lõikedetail vajab DXF- või DWG-algfaili.", "PDF-, STEP- ja IGES-impordi mõõtkava kinnitati impordil; kasuta režiimi 'Puhas joonis'.")
            Return
        End If
        If result.ScaleState = "Error" Then
            SetFailure(result.ScaleText & ": " & If(result.ErrorText, ""), If(result.ErrorText, ""))
            Return
        End If
        Dim selected = result.Contours.Where(Function(c) c.Selected).ToList()
        Dim points = selected.SelectMany(Function(c) c.Points).ToList()
        If points.Count > 0 Then
            _sourceWidth = points.Max(Function(p) p.X) - points.Min(Function(p) p.X)
            _sourceHeight = points.Max(Function(p) p.Y) - points.Min(Function(p) p.Y)
        End If
        Dim real As Double, sentence As String, computed As CutPartLevel
        If result.HasScaleDecision Then
            real = If(result.FillsRealSize, SourceWidth * result.Scale.GetValueOrDefault(0), 0)
            sentence = result.ScaleMessage
            computed = If(result.ScaleState = "Ok", CutPartLevel.Ok, If(result.ScaleState = "Check" OrElse result.ScaleState = "Assumed", CutPartLevel.Warn, CutPartLevel.Error))
        Else
            ' Vihjeteta joonis: faili ühik ja vanema analüüsi mõõtkava (Calculaatori varutee).
            real = If(result.UnitsKnown, SourceWidth, 0)
            computed = CutPartLevel.Neutral
            If result.FallbackScale.HasValue AndAlso result.FallbackScale.Value > 0 Then
                real = SourceWidth * result.FallbackScale.Value : computed = CutPartLevel.Warn
            End If
            If result.FallbackConflict Then
                real = 0 : computed = CutPartLevel.Error
            End If
            sentence = If(result.FallbackMessage.Length > 0, result.FallbackMessage, "Kontrolli mõõtkava.")
            If real <= 0 Then
                sentence &= " Sisesta tegelik laius mm."
                computed = CutPartLevel.Error
            End If
        End If
        Dim widthMissing = Not (real > 0 AndAlso Double.IsFinite(real))
        If widthMissing Then real = 0
        _realWidth = real
        Dim open = result.ViewChoiceOpen
        If open Then
            computed = CutPartLevel.Choose
        ElseIf result.SelectionProblem IsNot Nothing Then
            computed = CutPartLevel.Error
        ElseIf computed = CutPartLevel.Ok AndAlso (result.MainViewWarning.Length > 0 OrElse result.PartCount > 1) Then
            computed = CutPartLevel.Warn
        End If
        ' Kava p 4: tegeliku laiuseta või detailideta valik on punane ka siis, kui mõõtkava otsus on Ok või Check (mitte-mm fail: mõõtkava on teada, laius mitte;
        ' Calculaator jätaks sellise rea rohelisena, kuid ei lubaks seda märkida). Muidu oleks rida roheline või kollane, aga mitte kasutatav ja
        ' „Märgi kõik kasutatavad“ jätaks selle põhjuseta märkimata. Vaate valikut ootav rida jääb siniseks: valik tuleb enne.
        Dim noParts = ""
        If Not open AndAlso result.SelectionProblem Is Nothing Then
            If widthMissing Then
                If sentence.IndexOf("tegelik laius", StringComparison.OrdinalIgnoreCase) < 0 Then sentence &= " Sisesta tegelik laius mm."
                computed = CutPartLevel.Error
            End If
            If result.PartCount <= 0 Then
                noParts = " Valikust ei teki ühtegi detaili."
                computed = CutPartLevel.Error
            End If
        End If
        Dim text = If(open, "VAJAB VAATE VALIKUT. ", "") & $"{result.PartCount} detaili · {selected.Count} valitud kontuuri. " &
            If(result.FrameRemoved, "Leheraam ja lisavaated eemaldatud. ", "") & sentence &
            If(result.MainViewWarning.Length > 0, " " & result.MainViewWarning, "") & If(result.MainViewChoice.Length > 0, " " & result.MainViewChoice, "") &
            If(result.PartCount > 1, $" Valikus on {result.PartCount} eraldi detaili: iga detail salvestatakse eraldi faili.", "") &
            If(result.SelectionProblem IsNot Nothing, " " & result.SelectionProblem, "") & noParts
        Dim lines As New List(Of String) From {text}
        If open Then
            For Each view In result.Views
                lines.Add($"Vaade {view.Index + 1} (kontuur #{view.ContourId + 1}{If(view.Recommended, ", soovitus", "")}): joonistatud {view.DrawnWidth.ToString("0.#", CultureInfo.InvariantCulture)} × {view.DrawnHeight.ToString("0.#", CultureInfo.InvariantCulture)}, {view.SizeSentence}, mõõte {view.Dimensions}, auke {view.Holes}.")
            Next
        End If
        lines.AddRange(result.ScaleNotes)
        lines.AddRange(result.Warnings)
        analysedStatus = text
        analysedDetail = String.Join(Environment.NewLine, lines.Where(Function(line) Not String.IsNullOrWhiteSpace(line)).Distinct())
        _status = analysedStatus : _detail = analysedDetail : _level = computed
    End Sub

    ''' <summary>Rida pärast ebaõnnestunud analüüsi või lugemist: põhjus sõnadega (täielik erind on logis).</summary>
    Public Sub SetFailure(reason As String, detail As String)
        _reviewed = False
        _status = reason : _detail = detail : _level = CutPartLevel.Error
    End Sub

    ''' <summary>Operaatori mõõtkava (nt "6", "×6", "0,5"): arvutab tegeliku laiuse ja tühistab kinnituse. Vigane arv: ArgumentException.</summary>
    Public Sub SetScaleText(text As String)
        Dim value = ParseNumber(text, "mõõtkava")
        SetRealWidth(If(SourceWidth > 0 AndAlso value > 0, SourceWidth * value, 0))
    End Sub

    ''' <summary>Operaatori tegelik laius mm (nt "100", "12,5 mm"): arvutab mõõtkava ja tühistab kinnituse.</summary>
    Public Sub SetRealWidthText(text As String)
        SetRealWidth(ParseNumber(text, "tegelik laius"))
    End Sub

    Private Sub SetRealWidth(value As Double)
        If Result Is Nothing OrElse Result.ScaleState = "Error" OrElse Result.ScaleState = "NotApplicable" Then Throw New InvalidOperationException(Name & ": analüüsi tulemus puudub, mõõtkava ei saa sisestada.")
        If NeedsViewChoice Then Throw New InvalidOperationException(Name & ": vali enne vaade ('Vali vaade…'): mõõtkava ja tegelik laius arvutatakse valitud vaate mõõtudest.")
        If RealWidth.Equals(value) Then Return
        _realWidth = value
        _reviewed = False
        _scaleEdited = True
        Dim mine = If(RealWidth > 0, FormattableString.Invariant($"Mõõtkava käsitsi: ×{Scale:0.####} → päris {SizeText} mm."), "Mõõtkava ja tegelik laius on käsitsi tühjendatud: sisesta mõõtkava või tegelik laius.")
        _status = mine & " Analüüs: " & analysedStatus
        _detail = mine & Environment.NewLine & analysedDetail
        If RealWidth <= 0 OrElse Result.SelectionProblem IsNot Nothing OrElse Result.PartCount <= 0 Then
            _level = CutPartLevel.Error
        ElseIf Result.PartCount > 1 Then
            _level = CutPartLevel.Warn
        Else
            _level = CutPartLevel.Ok
        End If
    End Sub

    ''' <summary>Kinnituse linnuke. False (põhjusega), kui rida ootab vaate valikut või seda ei saa eksportida.</summary>
    Public Function TrySetReviewed(value As Boolean, ByRef reason As String) As Boolean
        reason = Nothing
        If value AndAlso NeedsViewChoice Then
            reason = Name & ": joonisel on mitu sarnast vaadet. Vali vaade ('Vali vaade…'), alles siis saab faili kinnitada."
            Return False
        End If
        If value AndAlso Not CanExport Then
            reason = Name & ": puudub kasutatav kontuur või tegelik laius mm." & If(Result?.SelectionProblem IsNot Nothing, " " & Result.SelectionProblem, "")
            Return False
        End If
        _reviewed = value
        Return True
    End Function

    ''' <summary>Operaatori valik sarnaste vaadete vahel (vaate valiku akna „Kinnita see vaade“): rida saab selle vaate kontuurid ja mõõtkava;
    ''' käsitsi sisestatud mõõtkava kuulus teisele vaatele ja kaob. Valik kinnitab rea ainult siis, kui rida on pärast seda roheline.</summary>
    Public Sub ChooseView(index As Integer)
        If Result Is Nothing Then Throw New InvalidOperationException(Name & ": analüüsi tulemus puudub.")
        Assign(DrawingPrepAnalysis.ChooseView(Result, index))
        _reviewed = IsUsable
    End Sub

    ''' <summary>„Märgi kõik kasutatavad“ (selected = True) märgib ainult rohelised read; False eemaldab kõik märgid. Tagastab olekurea teksti.</summary>
    Public Shared Function MarkUsable(rows As IEnumerable(Of CutPartRow), selected As Boolean) As String
        Dim list = rows.ToList()
        Dim marked = 0, viewOpen = 0, blocked = 0, looked = 0
        For Each row In list
            row._reviewed = selected AndAlso row.IsUsable
            If row.Reviewed Then
                marked += 1
            ElseIf selected AndAlso row.NeedsViewChoice Then
                viewOpen += 1
            ElseIf selected AndAlso row.ScaleBlocked Then
                blocked += 1
            ElseIf selected AndAlso (row.NeedsLook OrElse row.Level = CutPartLevel.Warn) Then
                looked += 1
            End If
        Next
        If Not selected Then Return "Kõigi failide märgistus eemaldatud."
        Return $"Märgitud {marked}/{list.Count} rohelist faili." &
            If(viewOpen > 0, $" {viewOpen} vajab vaate valikut ('Vali vaade…').", "") &
            If(blocked > 0, $" {blocked} mõõtkava on teadmata või vastuolus: sisesta mõõtkava või tegelik laius.", "") &
            If(looked > 0, $" {looked} kollast: vaata rida ja märgi see ise.", "")
    End Function

    ''' <summary>Salvestuse tulemus real: failide arv; lähendatud lõigud teevad rea kollaseks (põhjusega); lõikekihil välja jäetud lahtised jooned
    ''' on vihjes. Kinnitus jääb.</summary>
    Public Sub NoteExport(files As IReadOnlyList(Of CutPartFile))
        Dim approximated = files.Sum(Function(f) f.ApproximatedEdges)
        Dim unclassified = files.Sum(Function(f) f.UnclassifiedEntities)
        Dim note = $"Salvestatud {files.Count} faili." & If(approximated > 0, $" ⚠ {approximated} lõiku polüjoonena ({String.Join(", ", files.SelectMany(Function(f) f.ApproximationKinds).Distinct())}): algobjekti ei leitud, vt andmefail.", "")
        _status = note & " " & _status
        _detail = note & Environment.NewLine & If(unclassified > 0, $"{unclassified} lahtist joont või valimata kontuuri lõikekihil jäeti välja (kihi nimi ei ütle, kas painutus või märgistus)." & Environment.NewLine, "") & _detail
        If approximated > 0 Then _level = CutPartLevel.Warn
    End Sub

    ' Andmefaili mõõtkava päritolu: operator (sisestatud), assumed_mm (×1 faili ühikust), dimensions (joonise mõõdud), file_units
    ' (vihjeteta joonis, ühik mm); Nothing = teadmata.
    Public ReadOnly Property ScaleOrigin As String
        Get
            If ScaleEdited Then Return "operator"
            If Result Is Nothing Then Return Nothing
            If Result.HasScaleDecision Then Return If(Result.ScaleState = "Assumed", "assumed_mm", "dimensions")
            If Result.FallbackScale.HasValue Then Return "dimensions"
            Return If(Result.UnitsKnown, "file_units", Nothing)
        End Get
    End Property

    ''' <summary>Ekspordi päring reast (CutPartExport.Export): valitud kontuurid, mõõtkava ja andmefaili väljad. Rida peab olema eksporditav;
    ''' kinnitus (Reviewed) kantakse päringusse ja Export keeldub kinnitamata päringust, nii et andmefail ei väida kinnitust, mida ei olnud.</summary>
    Public Function ToRequest(targets As IReadOnlyList(Of String)) As CutPartRequest
        If Not CanExport Then Throw New InvalidOperationException(Name & ": puudub kasutatav kontuur või tegelik laius mm.")
        Return New CutPartRequest With {
            .SourcePath = SourcePath, .Rings = Result.SelectedRings, .Scale = Scale, .Targets = targets,
            .ScaleState = If(Result.HasScaleDecision, Result.ScaleState, Nothing), .ScaleEvidence = If(Result.HasScaleDecision, CType(Result.Evidence, Integer?), Nothing),
            .ScaleOrigin = ScaleOrigin, .ScaleEntered = ScaleEdited, .ViewChosen = Result.ViewChosenByOperator,
            .SheetFrame = Result.SheetFrame, .TitleBlocks = Result.TitleBlocks, .OtherViews = Math.Max(0, Result.Views.Count - 1), .Confirmed = Reviewed}
    End Function

    ' Rea tekst, kui algfail muutus pärast analüüsi (ExportParts keeldub).
    Public Const SourceChangedText As String = "Algfail muutus pärast analüüsi — analüüsi uuesti ja kinnita uuesti."

    ''' <summary>Salvestab kinnitatud rea (puhastaja „Salvesta lõikedetailid“ iga rea kohta eraldi): päring (ToRequest), CutPartExport.Export ja
    ''' tulemus reale (NoteExport). Salvestus loeb algfaili uuesti (CutPartSource), seega peab see olema sama mis analüüsi ajal
    ''' (DrawingPrepResult.IsCurrent: suurus ja muutmisaeg): muidu kaardistataks vana analüüsi kontuurid uue faili vastu (CAD-is lisatud auk
    ''' puuduks vaikselt) ja andmefail kannaks uue faili räsi. Muutunud, kadunud või loetamatu algfail: midagi ei kirjutata, rida on punane
    ''' (SourceChangedText), kinnitus tühistatakse ja tagastab Nothing. Muu viga tuleb erindina; puhastaja märgib selle rea ja salvestab
    ''' teised edasi.</summary>
    Public Function ExportParts(targets As IReadOnlyList(Of String)) As IReadOnlyList(Of CutPartFile)
        If Result IsNot Nothing AndAlso Not Result.IsCurrent() Then
            SetFailure(SourceChangedText, "Algfaili suurus või muutmisaeg erineb analüüsi omast (fail muudeti, asendati või kustutati pärast analüüsi); vana analüüsi kontuure uue faili vastu ei salvestata. Vali failid uuesti ('Vali CAD / PDF…') või vaheta režiim 'Puhas joonis' ja tagasi 'Lõikedetail': muutunud fail analüüsitakse uuesti. Siis kontrolli rida ja kinnita see uuesti.")
            Return Nothing
        End If
        Dim files = CutPartExport.Export(ToRequest(targets))
        NoteExport(files)
        Return files
    End Function

    ''' <summary>Arv nagu Calculaatoris (BatchDrawingRow.ParseNumber + NumberInput.TryParse): "12,5" = "12.5", lõpus võib olla "mm", ees "×". Tühi = 0.
    ''' Tuhandeid võib rühmitada ainult tühikuga ja kolmekaupa ("1 500,5" = 1500,5); "12 5", "1 50" ja "1 2 3" on vead, mitte 125, 150 ja 123.
    ''' Vigane või negatiivne: ArgumentException.</summary>
    Public Shared Function ParseNumber(text As String, what As String) As Double
        Dim t = If(text, "").Trim().TrimStart("×"c, "x"c, "X"c).Trim()
        If t.Length = 0 Then Return 0
        Dim value As Double
        If Not TryReadNumber(t, value) OrElse value < 0 Then Throw New ArgumentException($"Vigane {what} '{text}'. Näide: 12,5 või 12.5")
        Return value
    End Function

    Private Shared ReadOnly GroupSeparators As Char() = {" "c, ChrW(&HA0), ChrW(&H202F), ChrW(&H2009)}

    Private Shared Function IsAsciiDigit(c As Char) As Boolean
        Return c >= "0"c AndAlso c <= "9"c
    End Function

    ' Calculaatori NumberInput.TryParse (Core/Common/NumberInput.cs, TrySplit) ühikuga "mm": ',' ja '.' on kümnendkoma, üks eraldaja on alati kümnendkoma,
    ' kaks või rohkem on viga; tühikurühmad (' ', U+00A0, U+202F, U+2009) kehtivad ainult kujul 1-3 numbrit + täpselt kolm numbrit rühma kohta;
    ' märk '-', '+' või U+2212 on lubatud, kümnendlugu e/E, valuuta, NaN ja lõpmatus mitte. Tühi tekst on False.
    Private Shared Function TryReadNumber(text As String, ByRef value As Double) As Boolean
        value = 0
        Dim s = If(text, "").Trim()
        If s.Length = 0 Then Return False
        If s.Length > 2 AndAlso s.EndsWith("mm", StringComparison.OrdinalIgnoreCase) Then s = s.Substring(0, s.Length - 2).TrimEnd()
        Dim negative = False
        If s.Length > 0 AndAlso (s(0) = "-"c OrElse s(0) = "+"c OrElse s(0) = ChrW(&H2212)) Then
            negative = s(0) <> "+"c
            s = s.Substring(1)
        End If
        If s.Length = 0 Then Return False
        Dim whole = s, fraction = ""
        Dim separator = s.IndexOfAny({"."c, ","c})
        If separator >= 0 Then
            If s.IndexOfAny({"."c, ","c}, separator + 1) >= 0 Then Return False
            whole = s.Substring(0, separator)
            fraction = s.Substring(separator + 1)
        End If
        If Not fraction.All(AddressOf IsAsciiDigit) Then Return False
        Dim groups = whole.Split(GroupSeparators)
        If groups.Length > 1 AndAlso (groups(0).Length < 1 OrElse groups(0).Length > 3 OrElse groups.Skip(1).Any(Function(g) g.Length <> 3)) Then Return False
        If Not groups.All(Function(g) g.All(AddressOf IsAsciiDigit)) Then Return False
        Dim digits = String.Concat(groups)
        If digits.Length = 0 AndAlso fraction.Length = 0 Then Return False
        Dim invariant = If(negative, "-", "") & If(digits.Length = 0, "0", digits) & If(fraction.Length = 0, "", "." & fraction)
        If Not Double.TryParse(invariant, NumberStyles.AllowLeadingSign Or NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, value) OrElse Not Double.IsFinite(value) Then
            value = 0
            Return False
        End If
        If value = 0 Then value = 0 ' "-0" on 0
        Return True
    End Function
End Class
