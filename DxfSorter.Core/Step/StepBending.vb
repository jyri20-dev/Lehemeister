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
        ' Mahaarvamine Bystronicu tabelist / kinnitustest; NaN valtsitud osal.
        Public Property Deduction As Double = Double.NaN
        Public Property Source As String = ""
        Public Property RequiredTons As Double = Double.NaN
    End Class

    Public Class StepShopResult
        Public Property Pattern As FlatPattern
        Public ReadOnly Property Bends As New List(Of StepBendInfo)
        Public Property CanBend As Boolean = True
        Public Property MaxTons As Double = Double.NaN
        Public ReadOnly Property Problems As New List(Of String)
        Public ReadOnly Property Notes As New List(Of String)
    End Class

    ' STEP-detaili üldine lahtilaotus töökoja mahaarvamistega (sama BendCalculator, mis käsitsi sisestusel) ja iga painde pingi kontroll
    ' (320 t, 4100 mm, Bystronicu tööriistapiirid). Valtsitud osa (siseraadius > 4·t) laotatakse k-teguriga RolledKFactor ja seda ei kontrollita.
    Public Module StepBending
        Public Const RolledKFactor As Double = 0.45

        ' Ühe painde arvutus antud nurgaga: kaks pikka äärt, et vähima ääre hoiatus ei segaks.
        Public Function ProbeBend(setup As BendSetup, bendAngle As Double, Optional verified As VerifiedBends = Nothing) As FlatResult
            Dim flanges As New List(Of BendFlange) From {New BendFlange With {.Length = 1000, .BendAngle = bendAngle}, New BendFlange With {.Length = 1000}}
            Return BendCalculator.Calculate(flanges, DimensionMode.Outer, setup, verified)
        End Function

        Public Function ShopPattern(model As SheetMetalModel, setup As BendSetup, Optional verified As VerifiedBends = Nothing) As StepShopResult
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
                    If radius > SheetMetalModel.RolledRadiusFactor * t Then Return angle * Math.PI / 180 * (radius + RolledKFactor * t)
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
                If info.IsRolled Then
                    outcome.Notes.Add(label & ": suure raadiusega (r " & info.Radius.ToString("0.#", CultureInfo.CurrentCulture) & ") valtsitud osa — laotatud k-teguriga " & RolledKFactor.ToString("0.00", CultureInfo.CurrentCulture) & ", pinki ei kontrollitud. Kontrolli proovitükiga.")
                    Continue For
                End If
                Dim calculated = probe(info.Angle)
                info.Deduction = calculated.Bends(0).Deduction
                info.Source = BendCalculator.SourceText(calculated.Bends(0).Source)
                Dim verdict = BendCalculator.CheckMachine(calculated, setup, info.Length)
                info.RequiredTons = verdict.RequiredTons
                If Not Double.IsNaN(verdict.RequiredTons) AndAlso (Double.IsNaN(outcome.MaxTons) OrElse verdict.RequiredTons > outcome.MaxTons) Then outcome.MaxTons = verdict.RequiredTons
                If Not verdict.CanBend Then outcome.CanBend = False
                For Each problem In verdict.Problems
                    Dim line = label & ": " & problem
                    If Not outcome.Problems.Contains(line) Then outcome.Problems.Add(line)
                Next
                For Each note In verdict.Notes.Concat(calculated.Warnings)
                    If Not outcome.Notes.Contains(note) Then outcome.Notes.Add(note)
                Next
            Next
            Return outcome
        End Function
    End Module
End Namespace
