Namespace Bending

    Public Enum BendCheckState
        NoInput
        Calculating
        Passed
        Blocked
        Incomplete
        Alternative
    End Enum

    Public Enum SimulationState
        NotRun
        Feasible
        Infeasible
    End Enum

    ' Painde kontrolli üks otsus operaatorile: olek, ikoon (värvi kõrval, et olek oleks loetav ka värvita), pealkiri ja selgitus.
    Public Class BendCheckStatus
        Public Property State As BendCheckState
        Public Property Icon As String = ""
        Public Property Title As String = ""
        Public Property Detail As String = ""
        ' True: kontrolliga ei saadud kokkupõrke puudumist kinnitada.
        Public Property SimulationMissing As Boolean

        Public Overrides Function ToString() As String
            Return Icon & "  " & Title & If(Detail = "", "", " — " & Detail)
        End Function
    End Class

    ' Olekud (GitHubi ülesanne #5): Sisend puudub, Arvutan, Saab teha, Painutus blokeeritud.
    ' 1.13.87 (kasutaja 22.12.2026): roheline "Saab teha" ka siis, kui kokkupõrget ei saanud arvutada; põhjus on all väikselt.
    ' "Küsi operaatorilt üle" jääb ainult päris kahtlusele: pingi või tööriista piiri ei saanud kontrollida, äär on matriitsi jaoks
    ' napp või simulatsioon leidis võimaliku takistuse.
    Public Module BendStatus
        Public Const AskOperator As String = "Küsi operaatorilt üle"

        Public Function NoInput(message As String) As BendCheckStatus
            Return New BendCheckStatus With {.State = BendCheckState.NoInput, .Icon = "○", .Title = "Sisend puudub", .Detail = If(message, "")}
        End Function

        Public Function Calculating() As BendCheckStatus
            Return New BendCheckStatus With {.State = BendCheckState.Calculating, .Icon = "…", .Title = "Arvutan"}
        End Function

        Public Function WithAlternative(die As String, punch As String, fullyChecked As Boolean) As BendCheckStatus
            Return New BendCheckStatus With {.State = BendCheckState.Alternative, .Icon = "⚠",
                .Title = If(fullyChecked, "Sobib teiste tööriistadega", "Võimalik teise tööriistapaariga"),
                .Detail = "(" & die.Trim() & " / " & punch.Trim() & ")" &
                    If(fullyChecked, ".", " · kontroll osaline. Küsi operaatorilt üle.")}
        End Function

        ' Pingi ja tööriistade keeld on tähtsam kui simulatsioon; teostamatu simulatsioon blokeerib; tegemata simulatsioon märgitakse otsuse juurde.
        Public Function Decide(machineCanBend As Boolean, machineProblems As IEnumerable(Of String), simulation As SimulationState, simulationText As String, Optional machineCheckComplete As Boolean = True,
                               Optional advisory As String = Nothing, Optional possibleObstacle As Boolean = False) As BendCheckStatus
            Dim problems = If(machineProblems, Enumerable.Empty(Of String)()).Where(Function(p) Not String.IsNullOrWhiteSpace(p)).ToList()
            If Not machineCanBend Then
                Dim detail = If(problems.Count = 0, "Pink või tööriist ei luba seda painet.", problems(0) & If(problems.Count > 1, " (+" & (problems.Count - 1).ToString() & " veel)", ""))
                Return New BendCheckStatus With {.State = BendCheckState.Blocked, .Icon = "✖", .Title = "Painutus blokeeritud", .Detail = detail}
            End If
            If simulation = SimulationState.Infeasible Then
                Return New BendCheckStatus With {.State = BendCheckState.Blocked, .Icon = "✖", .Title = "Painutus blokeeritud", .Detail = If(String.IsNullOrWhiteSpace(simulationText), "Kokkupõrgeteta painutusjärjekorda ei leitud.", simulationText)}
            End If
            Dim asks = Not machineCheckComplete OrElse possibleObstacle OrElse If(advisory, "").Contains(AskOperator, StringComparison.Ordinal)
            If asks OrElse simulation = SimulationState.NotRun OrElse Not String.IsNullOrWhiteSpace(advisory) Then
                Dim reasons = {advisory, simulationText}.Where(Function(reason) Not String.IsNullOrWhiteSpace(reason)).Distinct().ToList()
                Dim detail = If(reasons.Count > 0, String.Join(" ", reasons),
                    If(simulation = SimulationState.NotRun, "Kokkupõrget ei kontrollitud.", "Vaata pingi kontrolli üksikasju."))
                If Not asks Then Return New BendCheckStatus With {.State = BendCheckState.Passed, .Icon = "✔", .Title = "Saab teha",
                    .Detail = detail, .SimulationMissing = simulation = SimulationState.NotRun}
                Return New BendCheckStatus With {.State = BendCheckState.Incomplete, .Icon = "⚠", .Title = AskOperator,
                    .Detail = detail, .SimulationMissing = simulation = SimulationState.NotRun}
            End If
            Return New BendCheckStatus With {.State = BendCheckState.Passed, .Icon = "✔", .Title = "Saab teha", .Detail = "Pink, tööriistad ja kokkupõrge on kontrollitud."}
        End Function
    End Module
End Namespace
