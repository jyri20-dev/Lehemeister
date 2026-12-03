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
        ' True: pink ja tööriistad on kontrollitud, aga kokkupõrke simulatsiooni ei tehtud.
        Public Property SimulationMissing As Boolean

        Public Overrides Function ToString() As String
            Return Icon & "  " & Title & If(Detail = "", "", " — " & Detail)
        End Function
    End Class

    ' Olekud (GitHubi ülesanne #5): Sisend puudub, Arvutan, Kontroll läbitud, Painutus blokeeritud.
    Public Module BendStatus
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
                    If(fullyChecked, ".", " · teadaolevad piirid sobivad, kontroll osaline.")}
        End Function

        ' Pingi ja tööriistade keeld on tähtsam kui simulatsioon; teostamatu simulatsioon blokeerib; tegemata simulatsioon märgitakse otsuse juurde.
        Public Function Decide(machineCanBend As Boolean, machineProblems As IEnumerable(Of String), simulation As SimulationState, simulationText As String, Optional machineCheckComplete As Boolean = True) As BendCheckStatus
            Dim problems = If(machineProblems, Enumerable.Empty(Of String)()).Where(Function(p) Not String.IsNullOrWhiteSpace(p)).ToList()
            If Not machineCanBend Then
                Dim detail = If(problems.Count = 0, "Pink või tööriist ei luba seda painet.", problems(0) & If(problems.Count > 1, " (+" & (problems.Count - 1).ToString() & " veel)", ""))
                Return New BendCheckStatus With {.State = BendCheckState.Blocked, .Icon = "✖", .Title = "Painutus blokeeritud", .Detail = detail}
            End If
            If simulation = SimulationState.Infeasible Then
                Return New BendCheckStatus With {.State = BendCheckState.Blocked, .Icon = "✖", .Title = "Painutus blokeeritud", .Detail = If(String.IsNullOrWhiteSpace(simulationText), "Kokkupõrgeteta painutusjärjekorda ei leitud.", simulationText)}
            End If
            If Not machineCheckComplete Then
                Dim detail = If(String.IsNullOrWhiteSpace(simulationText), "Vaata pingi kontrolli üksikasju.", simulationText)
                Return New BendCheckStatus With {.State = BendCheckState.Incomplete, .Icon = "⚠", .Title = "Kontroll osaline", .Detail = detail,
                    .SimulationMissing = simulation = SimulationState.NotRun}
            End If
            If simulation = SimulationState.NotRun Then
                Return New BendCheckStatus With {.State = BendCheckState.Passed, .Icon = "✔", .Title = "Kontroll läbitud, simulatsioonita", .SimulationMissing = True,
                    .Detail = "Pink ja tööriistad lubavad; kokkupõrget ei kontrollitud" & If(String.IsNullOrWhiteSpace(simulationText), ".", " (" & simulationText.TrimEnd("."c) & ").")}
            End If
            Return New BendCheckStatus With {.State = BendCheckState.Passed, .Icon = "✔", .Title = "Kontroll läbitud", .Detail = "Pink, tööriistad ja kokkupõrge on kontrollitud."}
        End Function
    End Module
End Namespace
