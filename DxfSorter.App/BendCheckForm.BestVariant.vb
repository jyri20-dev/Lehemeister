Imports System.Windows.Forms
Imports DxfSorter.Bending

' 1.13.53 (kasutaja 21.12.2026: "kui ma impordin sisse, siis automaatselt vaataks ka parima variandi, mis pingis, mis tööriistad"):
' pärast joonise avamist ja tööriistade automaatset valikut proovitakse Xpert 320 ja Xpert 150. Kummalgi pingil esmalt joonise järgi
' valitud paar; kui sellega ei saa, selle pingi esimene sobiv paar (sama järjestus mis nupul "Rakenda soovitatud paar").
' Parim: pink ja simulatsioon läbitud enne osalist kontrolli; võrdsel juhul jääb pink, mis oli valitud. Kui kummalgi ei saa,
' jääb valitud pink ja põhjus on näha nagu ikka. Robotpink (programm TecZone'is) ei ole automaatses valikus.
Partial Friend Class BendCheckForm
    Private Class PressOption
        Public Machine As String = ""
        Public DieName As String = ""
        Public PunchName As String = ""
        ' 0 = ei saa, 1 = piirid sobivad (osa kontrolle vajab kinnitamist), 2 = ka simulatsioon läbitud.
        Public Score As Integer
        Public Reason As String = ""
    End Class

    Private choosingPress As Boolean
    ' Lahtilaotuse DXF-i ribad: pingi vahetusel arvutatakse välismõõdud uue pingi mahaarvamisega uuesti.
    Private flatStrips As Double()

    Private Sub ChooseBestPress(fileName As String)
        ' Jagatud painutuse avamisel jääb saatja valitud pink ja tööriistad (ApplyShareJob).
        If Not AutoSuggestTools OrElse choosingPress OrElse openingShare OrElse bystronic Is Nothing OrElse IsDisposed Then Return
        Dim original = SelectedMachine()
        Dim materialName = SelectedMaterial()?.Name
        Dim presses = {PressBrakeMachine.Xpert320Name, PressBrakeMachine.Xpert150Name}.Where(Function(m) machineBox.Items.Contains(m)).
            OrderBy(Function(m) If(String.Equals(m, original, StringComparison.OrdinalIgnoreCase), 0, 1)).ToList()
        If presses.Count < 2 OrElse materialName Is Nothing OrElse Not presses(0).Equals(original, StringComparison.OrdinalIgnoreCase) Then Return
        Dim startDie = SelectedDieName(), startPunch = SelectedPunchName()
        Dim options As New List(Of PressOption)
        choosingPress = True
        Cursor = Cursors.WaitCursor
        Try
            For Each press In presses
                options.Add(EvaluatePress(press, materialName, startDie, startPunch))
            Next
            ' OrderByDescending on stabiilne: võrdse tulemuse korral jääb enne valitud pink.
            Dim best = options.OrderByDescending(Function(o) o.Score).First()
            Dim chosen = If(best.Score > 0, best, options(0))
            If best.Score = 0 Then
                chosen = New PressOption With {.Machine = original, .DieName = startDie, .PunchName = startPunch}
            End If
            ApplyPress(chosen.Machine, chosen.DieName, chosen.PunchName)
            Dim lines As New List(Of String)
            If best.Score > 0 Then
                lines.Add("Parim variant: " & best.Machine & " · " & best.DieName.Trim() & " + " & best.PunchName.Trim() & " (" & ScoreText(best.Score) & ").")
                If Not String.Equals(best.Machine, original, StringComparison.OrdinalIgnoreCase) Then lines.Add("Pink vahetati: " & original & " → " & best.Machine & ".")
            Else
                lines.Add("Kummalgi pingil ei leitud sobivat paari: pink ja tööriistad jäid samaks, põhjus on all.")
            End If
            For Each other In options.Where(Function(o) o IsNot best)
                lines.Add(other.Machine & ": " & If(other.Score > 0, other.DieName.Trim() & " + " & other.PunchName.Trim() & " (" & ScoreText(other.Score) & ")", "ei saa" & If(other.Reason = "", "", " – " & other.Reason)) & ".")
            Next
            stepLabel.Text &= Environment.NewLine & String.Join(Environment.NewLine, lines)
            Diagnostics.EventInfo("Painde kontroll: parim pink", String.Join(" | ", lines), fileName)
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is System.IO.InvalidDataException
            ' Variantide võrdlus ei tohi avamist katki teha: jääb esialgne pink ja tööriistad.
            Diagnostics.EventInfo("Painde kontroll: parim pink", ex.Message, fileName)
            ApplyPress(original, startDie, startPunch)
        Finally
            choosingPress = False
            Cursor = Cursors.Default
        End Try
    End Sub

    Private Function EvaluatePress(press As String, materialName As String, dieName As String, punchName As String) As PressOption
        Dim result As New PressOption With {.Machine = press}
        machineBox.SelectedItem = press
        If Not String.Equals(SelectedMaterial()?.Name, materialName, StringComparison.OrdinalIgnoreCase) Then
            result.Reason = "materjali " & materialName & " ei ole selle pingi andmetes"
            Return result
        End If
        SelectToolsByName(dieName, punchName)
        RefreshFlatRows()
        RecalculateNow()
        Dim status = lastStatus
        If status IsNot Nothing AndAlso (status.State = BendCheckState.Passed OrElse status.State = BendCheckState.Incomplete) Then
            result.DieName = SelectedDieName() : result.PunchName = SelectedPunchName()
            result.Score = If(status.State = BendCheckState.Passed AndAlso Not status.SimulationMissing, 2, 1)
            Return result
        End If
        If status IsNot Nothing Then
            Dim firstLine = If(status.Detail, "").Split({vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
            result.Reason = If(String.IsNullOrWhiteSpace(firstLine), status.Title, firstLine.Trim())
            If result.Reason.Length > 180 Then result.Reason = result.Reason.Substring(0, 177) & "…"
        End If
        Dim selected = CurrentSetupFromInputs()
        If selected.Material Is Nothing OrElse selected.Die Is Nothing OrElse selected.Punch Is Nothing Then Return result
        For Each candidate In BendAdvisor.AlternativeSetups(bystronic, selected)
            Dim fits = CheckAlternative(candidate)
            If Not fits.HasValue Then Continue For
            result.DieName = candidate.Die.Name : result.PunchName = candidate.Punch.Name
            result.Score = If(fits.Value, 2, 1)
            Exit For
        Next
        Return result
    End Function

    Private Sub ApplyPress(press As String, dieName As String, punchName As String)
        If machineBox.Items.Contains(press) Then machineBox.SelectedItem = press
        SelectToolsByName(dieName, punchName)
        RefreshFlatRows()
        RecalculateNow()
    End Sub

    ' Lahtilaotuse DXF: välismõõdud valitud pingi ja tööriistade mahaarvamisega (nagu avamisel).
    Private Sub RefreshFlatRows()
        If inputMode <> "flat-dxf" OrElse flatStrips Is Nothing OrElse flatStrips.Length < 2 Then Return
        Dim outerLengths = OuterLengthsFromFlat(flatStrips, CurrentSetupFromInputs())
        Dim values As New List(Of Double)
        For i = 0 To outerLengths.Length - 1
            values.Add(outerLengths(i))
            If i < outerLengths.Length - 1 Then values.Add(90)
        Next
        SetRows(values.ToArray())
    End Sub

    Private Sub SelectToolsByName(dieName As String, punchName As String)
        Dim lower = dieBox.Items.OfType(Of DieChoice)().FirstOrDefault(Function(choice) String.Equals(choice.Tool.Name.Trim(), If(dieName, "").Trim(), StringComparison.OrdinalIgnoreCase))
        If lower IsNot Nothing Then dieBox.SelectedItem = lower
        ' Matriitsi vahetus täidab templite loendi uuesti.
        Dim upper = punchBox.Items.OfType(Of PunchChoice)().FirstOrDefault(Function(choice) String.Equals(choice.Tool.Name.Trim(), If(punchName, "").Trim(), StringComparison.OrdinalIgnoreCase))
        If upper IsNot Nothing Then punchBox.SelectedItem = upper
    End Sub

    Private Function SelectedDieName() As String
        Return If(TryCast(dieBox.SelectedItem, DieChoice)?.Tool.Name, "")
    End Function

    Private Function SelectedPunchName() As String
        Return If(TryCast(punchBox.SelectedItem, PunchChoice)?.Tool.Name, "")
    End Function

    Private Shared Function ScoreText(score As Integer) As String
        Return If(score >= 2, "pink ja simulatsioon läbitud", "piirid sobivad, osa kontrolle vajab kinnitamist")
    End Function
End Class
