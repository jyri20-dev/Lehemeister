Imports System.Globalization

Namespace Bending

    ' Painde järjekorra riba simulatsiooni kohal (1.13.31, kasutaja soov 20.12.2026): üks kirje = üks samm pingis.
    ' Tekstid tehakse siin (testitav), rakendus ainult joonistab. Kirje ütleb, mitmes samm, milline paine (P-number nagu tabelis ja
    ' lahtilaotusel), suund ja nurk ning mida detailiga enne seda sammu teha (pööra ümber / vaheta otsad).
    Public Class BendSequenceItem
        ' Sammu number 1…N.
        Public Property StepNumber As Integer
        ' Painde number tabelis (0-põhine).
        Public Property BendIndex As Integer
        Public Property Up As Boolean
        Public Property Angle As Double
        Public Property FlipBefore As Boolean
        Public Property TurnBefore As Boolean
        Public Property GaugeDistance As Double
        ' True: seda painet ei saa teha (kokkupõrge, lühike äär, tagapiire); Reason ütleb miks.
        Public Property Blocked As Boolean
        Public Property Reason As String = ""
        ' Painde nimi, kui see ei ole "P + number" (karbil "PL1 paine A"); tühi = P-number.
        Public Property Title As String = ""

        Private ReadOnly Property BendName As String
            Get
                Return If(Title.Length > 0, Title, "P" & (BendIndex + 1).ToString(CultureInfo.InvariantCulture))
            End Get
        End Property

        ' Lühike silt ribal: "P3 ↑90°".
        Public ReadOnly Property Caption As String
            Get
                Return BendName & " " & If(Up, "↑", "↓") & BendSequence.Degrees(Angle)
            End Get
        End Property

        ' Mida teha enne seda sammu: "" / "pööra ümber" / "vaheta otsad" / mõlemad.
        Public ReadOnly Property Handling As String
            Get
                Dim moves As New List(Of String)
                If FlipBefore Then moves.Add("pööra ümber")
                If TurnBefore Then moves.Add("vaheta otsad")
                Return String.Join(" + ", moves)
            End Get
        End Property

        ' Kohtspikker ja abitehnoloogia tekst.
        Public ReadOnly Property Summary As String
            Get
                Dim text = "Samm " & StepNumber.ToString(CultureInfo.InvariantCulture) & ": " & If(Title.Length > 0, Title, "paine " & BendName) &
                    If(Up, " üles ", " alla ") & BendSequence.Degrees(Angle)
                If GaugeDistance > 0 Then text &= ", tagapiire " & GaugeDistance.ToString("0.#", CultureInfo.InvariantCulture).Replace("."c, ","c) & " mm"
                If Handling.Length > 0 Then text &= ". Enne: " & Handling
                If Blocked Then text &= ". EI SAA TEHA" & If(Reason.Length > 0, ": " & Reason.TrimEnd("."c), "")
                Return text & "."
            End Get
        End Property
    End Class

    Public Module BendSequence
        ' Esitamise ajatelg ühe sammu sees: −SequenceLeadIn…0 tempel laskub, 0…1 painutus, siis SequenceHold seisab lõppnurgas,
        ' siis SequenceLeadOut jooksul tempel tõuseb.
        Public Const SequenceLeadIn As Double = 0.35
        Public Const SequenceHold As Double = 0.2
        Public Const SequenceLeadOut As Double = 0.3

        Friend Function Degrees(angle As Double) As String
            Return angle.ToString("0.#", CultureInfo.InvariantCulture).Replace("."c, ","c) & "°"
        End Function

        ' Riba kirjed simulatsiooni plaanist: tehtavad sammud plaani järjekorras, teostamatu plaani korral lõpus takistatud paine.
        Public Function ItemsForPlan(result As FlatResult, plan As SimulationResult) As List(Of BendSequenceItem)
            Dim items As New List(Of BendSequenceItem)
            If result Is Nothing OrElse plan Is Nothing Then Return items
            For Each planned In plan.Steps
                items.Add(New BendSequenceItem With {.StepNumber = items.Count + 1, .BendIndex = planned.BendIndex, .Up = UpOf(result, planned.BendIndex),
                    .Angle = planned.Angle, .FlipBefore = planned.FlipNeeded, .TurnBefore = planned.TurnNeeded, .GaugeDistance = planned.GaugeDistance})
            Next
            If Not plan.Feasible AndAlso plan.Failures.Count > 0 Then
                Dim failure = plan.Failures(0)
                If failure.BendIndex >= 0 AndAlso failure.BendIndex < result.BendCount Then
                    items.Add(New BendSequenceItem With {.StepNumber = items.Count + 1, .BendIndex = failure.BendIndex, .Up = UpOf(result, failure.BendIndex),
                        .Angle = result.Angles(failure.BendIndex), .GaugeDistance = failure.GaugeDistance, .Blocked = True, .Reason = If(failure.Text, "")})
                End If
            End If
            Return items
        End Function

        ' Riba kirjed etteantud järjekorrast ilma kokkupõrkekontrollita (karp, pinnalaotuse joonis): ainult number, suund ja nurk.
        Public Function ItemsForOrder(bendNumbers As IEnumerable(Of Integer), ups As IList(Of Boolean), angles As IList(Of Double)) As List(Of BendSequenceItem)
            Dim items As New List(Of BendSequenceItem)
            If bendNumbers Is Nothing Then Return items
            For Each bend In bendNumbers
                Dim known = bend >= 0 AndAlso ups IsNot Nothing AndAlso angles IsNot Nothing AndAlso bend < ups.Count AndAlso bend < angles.Count
                items.Add(New BendSequenceItem With {.StepNumber = items.Count + 1, .BendIndex = bend, .Up = If(known, ups(bend), True), .Angle = If(known, angles(bend), 0)})
            Next
            Return items
        End Function

        ' Riba kirjed karbi plaanist (1.13.32): sammud karbi painde nimedega ("PL1 paine A"), teostamatu plaani korral lõpus takistatud
        ' paine koos tagapiirde mõõduga, kui simulatsioon selle andis.
        Public Function ItemsForTrayPlan(plan As SimulationResult) As List(Of BendSequenceItem)
            Dim items As New List(Of BendSequenceItem)
            If plan Is Nothing Then Return items
            For Each planned In plan.Steps
                items.Add(New BendSequenceItem With {.StepNumber = items.Count + 1, .BendIndex = planned.BendIndex, .Title = BendSimulation.TrayBendName(planned.BendIndex),
                    .Up = True, .Angle = planned.Angle, .FlipBefore = planned.FlipNeeded, .TurnBefore = planned.TurnNeeded, .GaugeDistance = planned.GaugeDistance})
            Next
            If Not plan.Feasible AndAlso plan.Failures.Count > 0 Then
                Dim failure = plan.Failures(0)
                items.Add(New BendSequenceItem With {.StepNumber = items.Count + 1, .BendIndex = failure.BendIndex, .Title = BendSimulation.TrayBendName(failure.BendIndex),
                    .Up = True, .Angle = failure.Angle, .GaugeDistance = If(failure.GaugeDistance > 0, failure.GaugeDistance, 0), .Blocked = True, .Reason = If(failure.Text, "")})
            End If
            Return items
        End Function

        ' Ribal esile tõstetav kirje (1.13.32); shownStep = simulatsiooni samm. Kui pilt näitab takistust (samm on plaani tehtavate sammude
        ' järel ja plaanil on takistus), on esil takistatud paine ehk riba viimane kirje; kui takistusel ribal kirjet ei ole, ei tõsteta
        ' midagi esile (−1), et esil ei oleks vale samm. Muidu on esil näidatav samm, mitte kunagi takistatud paine.
        Public Function SequenceHighlight(items As IList(Of BendSequenceItem), plan As SimulationResult, shownStep As Integer) As Integer
            If items Is Nothing OrElse items.Count = 0 Then Return -1
            Dim last = items.Count - 1
            If plan Is Nothing Then Return Math.Min(Math.Max(shownStep, 0), last)
            If shownStep >= plan.Steps.Count AndAlso plan.Failures.Count > 0 Then Return If(items(last).Blocked, last, -1)
            Dim lastDone = Math.Min(items.Count, plan.Steps.Count) - 1
            If lastDone < 0 Then Return -1
            Return Math.Min(Math.Max(shownStep, 0), lastDone)
        End Function

        ' Riba sisu allkiri (1.13.32): järjekorra rida ja iga kirje kohtspikri tekst. Kui allkiri ei muutu, ei ole ribal midagi uuendada;
        ' ainult järjekorra reast ei piisa, sest tagapiire ja takistuse põhjus on kohtspikris, mitte real.
        Public Function SequenceSignature(items As IEnumerable(Of BendSequenceItem)) As String
            If items Is Nothing Then Return ""
            Return SequenceLine(items) & vbLf & String.Join(vbLf, items.Select(Function(item) item.Summary))
        End Function

        ' Üherealine tekst (kopeerimiseks ja protokolli): "1. P2 ↑90° → 2. P1 ↑90° → 3. ↻ P3 ↓45°".
        Public Function SequenceLine(items As IEnumerable(Of BendSequenceItem)) As String
            If items Is Nothing Then Return ""
            Return String.Join(" → ", items.Select(Function(item) item.StepNumber.ToString(CultureInfo.InvariantCulture) & ". " &
                If(item.FlipBefore, "↻ ", "") & If(item.TurnBefore, "↔ ", "") & item.Caption & If(item.Blocked, " ✖", "")))
        End Function

        Private Function UpOf(result As FlatResult, bend As Integer) As Boolean
            Return result.Ups Is Nothing OrElse bend >= result.Ups.Length OrElse result.Ups(bend)
        End Function

        ' Kaader, kus tempel ja ülemine tala on lift mm võrra üles tõstetud (lähenemine enne painet ja tagasitõus pärast).
        ' Kokkupõrke märgid jäävad välja: tõstetud asendit ei kontrollita.
        Public Function RaisedFrame(frame As SimulationFrame, lift As Double) As SimulationFrame
            If frame Is Nothing OrElse Not (lift > 0) Then Return frame
            Dim raise = Function(points As SimPoint()) If(points Is Nothing, Nothing, points.Select(Function(p) New SimPoint(p.X, p.Y + lift)).ToArray())
            Dim copy As New SimulationFrame With {
                .Part = frame.Part, .CrossWall = frame.CrossWall, .Punch = raise(frame.Punch), .Die = frame.Die, .Ram = raise(frame.Ram), .Table = frame.Table,
                .DieAdapter = frame.DieAdapter, .BackGauge = frame.BackGauge, .GaugeAxis = frame.GaugeAxis, .BendIndex = frame.BendIndex, .Angle = frame.Angle,
                .GaugeDistance = frame.GaugeDistance, .FailureKind = frame.FailureKind, .Thickness = frame.Thickness,
                .SegmentBend = frame.SegmentBend, .Flipped = frame.Flipped, .Turned = frame.Turned}
            copy.CrossWalls.AddRange(frame.CrossWalls)
            Return copy
        End Function

        ' Painde osa 0…1 ajatelje punktis (sujuv algus ja lõpp: 3t² − 2t³).
        Public Function SequenceBendProgress(phase As Double) As Double
            If Double.IsNaN(phase) Then Return 1
            Dim t = Math.Clamp(phase, 0, 1)
            Return t * t * (3 - 2 * t)
        End Function

        ''' <summary>1.41.0: ajatelje punkt, kus paindest on tehtud antud osa (SequenceBendProgress pöördfunktsioon, esitusriba lohistamiseks).</summary>
        Public Function SequencePhaseOf(progress As Double) As Double
            If Double.IsNaN(progress) OrElse progress >= 1 Then Return 1
            If progress <= 0 Then Return 0
            Return 0.5 - Math.Sin(Math.Asin(1 - 2 * progress) / 3)
        End Function

        ' Templi tõste (mm) ajatelje punktis; openHeight = kui kõrgele tempel avatud asendis tõuseb.
        Public Function SequencePunchLift(phase As Double, openHeight As Double) As Double
            If Double.IsNaN(phase) OrElse Not (openHeight > 0) Then Return 0
            Dim t = 0.0
            If phase < 0 Then
                t = Math.Clamp(-phase / SequenceLeadIn, 0, 1)
            ElseIf phase > 1 + SequenceHold Then
                t = Math.Clamp((phase - 1 - SequenceHold) / SequenceLeadOut, 0, 1)
            End If
            Return openHeight * t * t * (3 - 2 * t)
        End Function

        ' Avatud asendi kõrgus kaadri järgi: piisav, et detaili oleks näha templi alt (25…90 mm).
        Public Function PunchOpenHeight(frame As SimulationFrame) As Double
            If frame Is Nothing OrElse frame.Part Is Nothing OrElse frame.Part.Length = 0 Then Return 40
            Dim tall = frame.Part.Max(Function(p) p.Y) - frame.Part.Min(Function(p) p.Y)
            Return Math.Clamp(tall * 0.35 + 25, 25, 90)
        End Function
    End Module
End Namespace
