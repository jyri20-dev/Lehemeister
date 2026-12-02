Imports System.Globalization
Imports DxfSorter.Bending

Namespace StepImport

    ' Ühe STEP-ist loetud painde kokkuvõte töökoja andmetega.
    Public Class StepBendInfo
        Public Property Index As Integer
        Public Property Angle As Double
        Public Property Up As Boolean
        Public Property Radius As Double
        ' Painde pikkus kokku (kõik lõigud samal joonel).
        Public Property Length As Double
        Public Property IsRolled As Boolean
        ' Valtsitud osa sammude arv (1 = tavaline paine); Deduction ja RequiredTons on ühe sammu kohta.
        Public Property Steps As Integer = 1
        ' Mahaarvamine Bystronicu tabelist / kinnitustest; NaN valtsitud osal.
        Public Property Deduction As Double = Double.NaN
        Public Property Source As String = ""
        Public Property RequiredTons As Double = Double.NaN
    End Class

    Public Class StepShopResult
        Public Property Pattern As FlatPattern
        Public ReadOnly Property Bends As New List(Of StepBendInfo)
        Public Property CanBend As Boolean = True
        Public Property MachineCheckComplete As Boolean = True
        Public Property MaxTons As Double = Double.NaN
        ' Pinnalaotus (PL): lahtilaotuse ulatus risti painde joontega; NaN, kui painde jooned ei ole paralleelsed või neid ei ole.
        Public Property FlatLength As Double = Double.NaN
        ' Lahtilaotuse ulatus piki painde jooni (detaili laius); NaN nagu FlatLength.
        Public Property AlongLength As Double = Double.NaN
        Public ReadOnly Property Problems As New List(Of String)
        Public ReadOnly Property Notes As New List(Of String)
    End Class

    ' STEP-detaili üldine lahtilaotus töökoja mahaarvamistega (sama BendCalculator, mis käsitsi sisestusel) ja iga painde pingi kontroll
    ' (valitud pingi piirid, Bystronicu tööriistapiirid). Valtsitud osa (siseraadius > 4·t) laotatakse k-teguriga RolledKFactor ja seda ei kontrollita.
    Public Module StepBending
        Public Const RolledKFactor As Double = 0.45
        ' Valtsimise sammude vaikimisi arv: hulknurga nurk ei eemaldu kaarest rohkem kui RolledSagitta (mm).
        Public Const RolledSagitta As Double = 0.3
        Public Const RolledMaxSteps As Integer = 40

        Public Function DefaultRolledSteps(bendAngle As Double, innerRadius As Double, thickness As Double) As Integer
            Dim outer = Math.Max(innerRadius + thickness, 0.001)
            ' (ri + t)·(1/cos(β/2n) − 1) ≤ sagitta
            Dim half = Math.Acos(Math.Min(1, outer / (outer + RolledSagitta))) * 180 / Math.PI
            If half <= 0 Then Return RolledMaxSteps
            Return Math.Min(RolledMaxSteps, Math.Max(2, CInt(Math.Ceiling(bendAngle / (2 * half)))))
        End Function

        ' Ühe painde arvutus antud nurgaga: kaks pikka äärt, et vähima ääre hoiatus ei segaks.
        Public Function ProbeBend(setup As BendSetup, bendAngle As Double, Optional verified As VerifiedBends = Nothing) As FlatResult
            Dim flanges As New List(Of BendFlange) From {New BendFlange With {.Length = 1000, .BendAngle = bendAngle}, New BendFlange With {.Length = 1000}}
            Return BendCalculator.Calculate(flanges, DimensionMode.Outer, setup, verified)
        End Function

        ' rolledSteps (nurk, siseraadius → sammude arv): valtsitud osa arvutatakse n väikese paindena tabeli mahaarvamisega (nagu BySofti
        ' raadiuspaine); Nothing = k-tegur RolledKFactor ja pingi kontrollita.
        Public Function ShopPattern(model As SheetMetalModel, setup As BendSetup, Optional verified As VerifiedBends = Nothing, Optional rolledSteps As Func(Of Double, Double, Integer) = Nothing) As StepShopResult
            If model Is Nothing Then Throw New ArgumentNullException(NameOf(model))
            Dim outcome As New StepShopResult
            Dim probes As New Dictionary(Of Double, FlatResult)
            Dim probe = Function(angle As Double) As FlatResult
                            Dim key = Math.Round(angle, 2)
                            Dim found As FlatResult = Nothing
                            If Not probes.TryGetValue(key, found) Then
                                found = ProbeBend(setup, key, verified)
                                probes(key) = found
                            End If
                            Return found
                        End Function
            Dim t = model.Thickness
            Dim allowance As Func(Of Double, Double, Double) =
                Function(angle, radius)
                    If radius > SheetMetalModel.RolledRadiusFactor * t Then
                        If rolledSteps Is Nothing Then Return angle * Math.PI / 180 * (radius + RolledKFactor * t)
                        Dim n = Math.Max(2, rolledSteps(angle, radius))
                        Return Unfolder.BumpAllowance(angle, radius, t, n, probe(angle / n).Bends(0).Deduction)
                    End If
                    Return 2 * (radius + t) * Math.Tan(angle * Math.PI / 360) - probe(angle).Bends(0).Deduction
                End Function
            outcome.Pattern = Unfolder.Unfold(model, allowance)
            outcome.Notes.AddRange(model.Warnings)
            outcome.Notes.AddRange(outcome.Pattern.Warnings)
            For Each group In outcome.Pattern.BendLines.GroupBy(Function(b) b.BendIndex).OrderBy(Function(g) g.Key)
                Dim first = group.First()
                Dim info As New StepBendInfo With {.Index = group.Key, .Angle = first.Angle, .Up = first.Up, .Radius = first.Radius, .IsRolled = first.IsRolled, .Length = group.Sum(Function(b) b.Length)}
                outcome.Bends.Add(info)
                Dim label = "Paine " & (outcome.Bends.Count).ToString(CultureInfo.InvariantCulture)
                Dim stepCount = If(info.IsRolled AndAlso rolledSteps IsNot Nothing, Math.Max(2, rolledSteps(info.Angle, info.Radius)), 1)
                info.Steps = stepCount
                If info.IsRolled AndAlso stepCount > 1 Then outcome.Notes.Add(label & ": suure raadiusega (r " & info.Radius.ToString("0.#", CultureInfo.CurrentCulture) & ") osa on arvutatud " & stepCount.ToString(CultureInfo.InvariantCulture) & " sammuna à " & (info.Angle / stepCount).ToString("0.##", CultureInfo.CurrentCulture) & "°; pinnalaotus sõltub sammude arvust. Kontrolli proovitükiga.")
                If info.IsRolled AndAlso stepCount = 1 Then
                    outcome.MachineCheckComplete = False
                    outcome.Notes.Add(label & ": suure raadiusega (r " & info.Radius.ToString("0.#", CultureInfo.CurrentCulture) & ") valtsitud osa — laotatud k-teguriga " & RolledKFactor.ToString("0.00", CultureInfo.CurrentCulture) & ", pinki ei kontrollitud. Kontrolli proovitükiga.")
                    Continue For
                End If
                Dim calculated = probe(info.Angle / stepCount)
                info.Deduction = calculated.Bends(0).Deduction
                info.Source = BendCalculator.SourceText(calculated.Bends(0).Source)
                Dim verdict = BendCalculator.CheckMachine(calculated, setup, info.Length)
                info.RequiredTons = verdict.RequiredTons
                If Not Double.IsNaN(verdict.RequiredTons) AndAlso (Double.IsNaN(outcome.MaxTons) OrElse verdict.RequiredTons > outcome.MaxTons) Then outcome.MaxTons = verdict.RequiredTons
                If Not verdict.CanBend Then outcome.CanBend = False
                If Not verdict.IsComplete Then outcome.MachineCheckComplete = False
                For Each problem In verdict.Problems
                    Dim line = label & ": " & problem
                    If Not outcome.Problems.Contains(line) Then outcome.Problems.Add(line)
                Next
                For Each note In verdict.Notes.Concat(calculated.Warnings)
                    If Not outcome.Notes.Contains(note) Then outcome.Notes.Add(note)
                Next
            Next
            SetFlatLength(outcome)
            Return outcome
        End Function

        Private Sub SetFlatLength(outcome As StepShopResult)
            Dim lines = outcome.Pattern.BendLines.Where(Function(b) b.Length > 0.001).ToList()
            If lines.Count = 0 Then Return
            Dim dx = (lines(0).X2 - lines(0).X1) / lines(0).Length, dy = (lines(0).Y2 - lines(0).Y1) / lines(0).Length
            For Each line In lines
                ' Paralleelsus: ristkorrutis suunaga ≈ 0 (0,1°).
                If Math.Abs((line.X2 - line.X1) * dy - (line.Y2 - line.Y1) * dx) / line.Length > 0.002 Then Return
            Next
            Dim minAcross = Double.MaxValue, maxAcross = Double.MinValue, minAlong = Double.MaxValue, maxAlong = Double.MinValue
            For Each contour In outcome.Pattern.Contours
                For Each v In contour.ToPoints(0.01)
                    Dim across = -v.X * dy + v.Y * dx, along = v.X * dx + v.Y * dy
                    minAcross = Math.Min(minAcross, across) : maxAcross = Math.Max(maxAcross, across)
                    minAlong = Math.Min(minAlong, along) : maxAlong = Math.Max(maxAlong, along)
                Next
            Next
            If maxAcross > minAcross Then
                outcome.FlatLength = maxAcross - minAcross
                outcome.AlongLength = maxAlong - minAlong
            End If
        End Sub
    End Module
End Namespace
