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
        ' Töölaua vajalik ulatus, koos katkestustega paindejoonel.
        Public Property WorkingSpan As Double
        Public Property IsRolled As Boolean
        ' Kinnipressitud tagasipööre (180°): Deduction on mõõdetud voldi välispinnani (ClosedHem), pinki ega jõudu ei kontrollita.
        Public Property IsHem As Boolean
        ' Valtsitud osa sammude arv (1 = tavaline paine); Deduction ja RequiredTons on ühe sammu kohta.
        Public Property Steps As Integer = 1
        Public Property StepPitch As Double = Double.NaN
        Public Property MinimumStepPitch As Double = Double.NaN
        ' Mahaarvamine Bystronicu tabelist / kinnitustest; NaN valtsitud osal.
        Public Property Deduction As Double = Double.NaN
        Public Property Source As String = ""
        Public Property RequiredTons As Double = Double.NaN
    End Class

    Public Class StepShopResult
        Public Property Pattern As FlatPattern
        Public ReadOnly Property Bends As New List(Of StepBendInfo)
        Public Property CanBend As Boolean = True
        ''' <summary>Mudel oli kandiku joonisest lihtsustatud nurkadega (<see cref="SheetMetalModel.Corners"/>) ja nurgasälke ei saanud
        ''' lahtilaotuses taastada: seda lahtilaotust ei tohi lõigata.</summary>
        Public Property CornersMissing As Boolean
        Public Property MachineCheckComplete As Boolean = True
        Public Property MaxTons As Double = Double.NaN
        ' Pinnalaotus (PL): lahtilaotuse ulatus risti painde joontega; NaN, kui painde jooned ei ole paralleelsed või neid ei ole.
        Public Property FlatLength As Double = Double.NaN
        ' Lahtilaotuse ulatus piki painde jooni (detaili laius); NaN nagu FlatLength.
        Public Property AlongLength As Double = Double.NaN
        Public ReadOnly Property Problems As New List(Of String)
        Public ReadOnly Property Notes As New List(Of String)
        ''' <summary>Paindele liiga lähedal olevad avad (<see cref="FlatHoleCheck"/>); teated on ka <see cref="Notes"/>-is.</summary>
        Public ReadOnly Property HoleIssues As New List(Of FlatHoleIssue)
    End Class

    ' STEP-detaili üldine lahtilaotus töökoja mahaarvamistega (sama BendCalculator, mis käsitsi sisestusel) ja iga painde pingi kontroll
    ' (valitud pingi piirid, Bystronicu tööriistapiirid). Valtsitud osa (siseraadius > 4·t) laotatakse k-teguriga RolledKFactor ja seda ei kontrollita.
    Public Module StepBending
        Public Const RolledKFactor As Double = 0.45
        ' Valtsimise sammude vaikimisi arv: hulknurga nurk ei eemaldu kaarest rohkem kui RolledSagitta (mm).
        Public Const RolledSagitta As Double = 0.3
        Public Const RolledMaxSteps As Integer = 40

        ' Vorm kuvab STEP-ist leitud paksust kahe komakohaga.
        Public Function MatchesThickness(model As SheetMetalModel, thickness As Double) As Boolean
            Return model IsNot Nothing AndAlso Double.IsFinite(thickness) AndAlso
                Math.Abs(model.Thickness - thickness) <= 0.005 + 0.000000001
        End Function

        Public Function DefaultRolledSteps(bendAngle As Double, innerRadius As Double, thickness As Double) As Integer
            Dim outer = Math.Max(innerRadius + thickness, 0.001)
            ' (ri + t)·(1/cos(β/2n) − 1) ≤ sagitta
            Dim half = Math.Acos(Math.Min(1, outer / (outer + RolledSagitta))) * 180 / Math.PI
            Dim requested = If(half <= 0, RolledMaxSteps, CInt(Math.Min(RolledMaxSteps, Math.Ceiling(bendAngle / (2 * half)))))
            Return RolledStepCount(bendAngle, requested)
        End Function

        ' BendCalculator toetab vähemalt ühe kraadi suurust osapainet.
        Friend Function RolledStepCount(bendAngle As Double, requested As Integer) As Integer
            If bendAngle < 2 Then Return 1
            Dim maximum = CInt(Math.Floor(Math.Min(bendAngle, RolledMaxSteps)))
            Return Math.Clamp(requested, 2, maximum)
        End Function

        ' Ühe painde arvutus antud nurgaga: kaks pikka äärt, et vähima ääre hoiatus ei segaks.
        Public Function ProbeBend(setup As BendSetup, bendAngle As Double, Optional verified As VerifiedBends = Nothing) As FlatResult
            Dim flanges As New List(Of BendFlange) From {New BendFlange With {.Length = 1000, .BendAngle = bendAngle}, New BendFlange With {.Length = 1000}}
            Return BendCalculator.Calculate(flanges, DimensionMode.Outer, setup, verified, allowPartMatch:=False)
        End Function

        ' rolledSteps (nurk, siseraadius → sammude arv): valtsitud osa arvutatakse n väikese paindena tabeli mahaarvamisega (nagu BySofti
        ' raadiuspaine); Nothing = k-tegur RolledKFactor ja pingi kontrollita.
        Public Function ShopPattern(model As SheetMetalModel, setup As BendSetup, Optional verified As VerifiedBends = Nothing, Optional rolledSteps As Func(Of Double, Double, Integer) = Nothing) As StepShopResult
            If model Is Nothing Then Throw New ArgumentNullException(NameOf(model))
            If setup Is Nothing Then Throw New ArgumentNullException(NameOf(setup))
            If Not MatchesThickness(model, setup.Thickness) Then
                Throw New ArgumentException("Valitud paksus " & setup.Thickness.ToString("0.##", CultureInfo.CurrentCulture) &
                    " mm ei vasta STEP-i paksusele " & model.Thickness.ToString("0.##", CultureInfo.CurrentCulture) & " mm.", NameOf(setup))
            End If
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
            Dim steps As New Dictionary(Of (Double, Double), Integer)
            Dim stepsFor = Function(angle As Double, radius As Double) As Integer
                               If rolledSteps Is Nothing Then Return 1
                               Dim count As Integer
                               Dim key = (angle, radius)
                               If Not steps.TryGetValue(key, count) Then
                                   count = RolledStepCount(angle, rolledSteps(angle, radius))
                                   steps.Add(key, count)
                               End If
                               Return count
                           End Function
            Dim hem = ClosedHem.Deduction(setup)
            Dim allowance As Func(Of Double, Double, Double) =
                Function(angle, radius)
                    ' Tagasipööre: välistagasilöök voldi välispinnani (ri + t), mitte (ri + t)·tan(β/2), mis 180° juures on lõpmatu.
                    If ClosedHem.IsHem(angle) Then Return 2 * ClosedHem.OuterSetback(radius, t) - hem.Deduction
                    If radius > SheetMetalModel.RolledRadiusFactor * t Then
                        Dim n = stepsFor(angle, radius)
                        If n = 1 Then Return angle * Math.PI / 180 * (radius + RolledKFactor * t)
                        Return Unfolder.BumpAllowance(angle, radius, t, n, probe(angle / n).Bends(0).Deduction)
                    End If
                    Return 2 * (radius + t) * Math.Tan(angle * Math.PI / 360) - probe(angle).Bends(0).Deduction
                End Function
            outcome.Pattern = Unfolder.Unfold(model, allowance, If(rolledSteps Is Nothing, Nothing, stepsFor))
            If model.Corners IsNot Nothing AndAlso model.Corners.CornerCuts.Count > 0 Then
                ' Kandik joonislehelt: ristuvate painete nurk lõigati mudelist välja, sälgu tipp tagasi joonise järgi.
                ' 1.20.0: valitud nurga leevendused – terava sälguga nurkades jääb lahtilaotusse mudelist välja lõigatud ruut.
                Dim relief = If(model.Corners.KeepCornerRelief, model.Corners.SharpCornerCount, 0)
                Dim restored = BentSolidStep.RestoreCorners(outcome.Pattern, model.Corners.DrawingContour, model.Corners, shapedOnly:=relief > 0)
                Dim expected = model.Corners.CornerCuts.Count - relief
                If restored = expected Then
                    If restored > 0 Then outcome.Notes.Add("Kandiku nurgasälkude tipud on lahtilaotuses joonise järgi tagasi pandud (" & restored.ToString(CultureInfo.InvariantCulture) & ").")
                    If relief > 0 Then
                        outcome.Notes.Add("Nurga leevendused (" & relief.ToString(CultureInfo.InvariantCulture) & "): lahtilaotuses on ristuvate painete nurgas kuni " &
                                          model.Corners.ReliefSide.ToString("0.#", CultureInfo.CurrentCulture) & " mm ruut välja lõigatud (kahe painde ühine tsoon). Kontrolli, et see sobib detailile.")
                    End If
                Else
                    outcome.CornersMissing = True
                    outcome.Problems.Add("Lahtilaotuse nurgasälke ei saanud joonise järgi taastada (" & restored.ToString(CultureInfo.InvariantCulture) & " / " &
                                         expected.ToString(CultureInfo.InvariantCulture) & "): seda lahtilaotust ei lõigata, kasuta joonise laotust.")
                End If
            End If
            If model.Corners IsNot Nothing AndAlso model.Corners.SkippedCutouts.Count > 0 Then
                ' Painde tsooni ulatuvad avad/kevendussälgud jäid tahkisest välja: lahtilaotusse joonise järgi tagasi.
                Dim back = BentSolidStep.RestoreCutouts(outcome.Pattern, model.Corners.DrawingContour, model.Corners)
                Dim wanted = model.Corners.SkippedCutouts.Count
                If back = wanted Then
                    outcome.Notes.Add("Painde tsooni ulatuvad avad/väljalõiked on lahtilaotuses joonise järgi tagasi pandud (" & back.ToString(CultureInfo.InvariantCulture) & ").")
                Else
                    outcome.CornersMissing = True
                    outcome.Problems.Add("Painde tsooni ulatuvaid avasid/väljalõikeid ei saanud lahtilaotusse taastada (" & back.ToString(CultureInfo.InvariantCulture) & " / " &
                                         wanted.ToString(CultureInfo.InvariantCulture) & "): seda lahtilaotust ei lõigata, kasuta joonise laotust.")
                End If
            End If
            outcome.Notes.AddRange(outcome.Pattern.Warnings)
            ' 1.28.1: joonisest tehtud mudeli märkused, mida kasutaja peab nägema (nt painde tsoon ulatub lehe servani).
            If model.Corners IsNot Nothing Then outcome.Notes.AddRange(model.Corners.UserNotes.Where(Function(note) Not outcome.Notes.Contains(note)))
            Dim bendsByIndex = model.Bends.ToDictionary(Function(b) b.Index)
            For Each group In outcome.Pattern.BendLines.GroupBy(Function(b) b.BendIndex).OrderBy(Function(g) g.Key)
                Dim first = group.First()
                Dim info As New StepBendInfo With {.Index = group.Key, .Angle = first.Angle, .Up = first.Up, .Radius = first.Radius, .IsRolled = first.IsRolled, .Length = group.Sum(Function(b) b.Length)}
                outcome.Bends.Add(info)
                Dim label = "Paine " & (outcome.Bends.Count).ToString(CultureInfo.InvariantCulture)
                Dim stepCount = If(info.IsRolled, stepsFor(info.Angle, info.Radius), 1)
                info.Steps = stepCount
                If stepCount > 1 Then
                    Dim marks = outcome.Pattern.MarkingLines.Where(Function(line) line.BendIndex = info.Index).GroupBy(Function(line) line.StepNumber).ToList()
                    info.StepPitch = first.Allowance / stepCount
                    info.MinimumStepPitch = BendSimulation.MinimumSupportedFlange(setup.Die.OpeningWidth, setup.Die.OpeningRadius, setup.Die.OpeningAngle, info.Angle / stepCount)
                    If info.StepPitch < info.MinimumStepPitch Then
                        outcome.MachineCheckComplete = False
                        outcome.Notes.Add(label & ": sammude vahe " & info.StepPitch.ToString("0.##", CultureInfo.CurrentCulture) &
                            " mm on väiksem kui matriitsi hinnanguline toetuspiir " & info.MinimumStepPitch.ToString("0.##", CultureInfo.CurrentCulture) & " mm. Kontrolli sammude plaani.")
                    End If
                    If marks.Count > 0 Then info.Length = Math.Max(info.Length, marks.Max(Function(lines) lines.Sum(Function(line) line.Length)))
                    If marks.Count <> stepCount Then
                        outcome.MachineCheckComplete = False
                        outcome.Notes.Add(label & ": kõigi sammude graveerimisjooni ei saanud kontuuriga lõigata.")
                    End If
                End If
                info.WorkingSpan = Math.Max(info.Length, bendsByIndex(info.Index).Length)
                If ClosedHem.IsHem(info.Angle) Then
                    info.IsHem = True
                    info.IsRolled = False
                    info.Steps = 1
                    info.Deduction = hem.Deduction
                    info.Source = "tagasipööre: " & hem.Detail
                    outcome.MachineCheckComplete = False
                    outcome.Notes.Add(label & ": kinnipressitud tagasipööre (180°, pikkus " & info.Length.ToString("0.#", CultureInfo.CurrentCulture) &
                        " mm) — eelpainutus teravnurga matriitsis, siis lamedaks pressimine. Mahaarvamine " & hem.Deduction.ToString("0.##", CultureInfo.CurrentCulture) &
                        " mm (" & hem.Detail & "), mõõdud voldi välispinnani. Pingi jõudu selle painde kohta ei kontrollitud.")
                    Dim preBend = ClosedHem.PreBendProblem(setup)
                    If preBend <> "" AndAlso Not outcome.Notes.Contains("Tagasipööre: " & preBend) Then outcome.Notes.Add("Tagasipööre: " & preBend)
                    Dim hemPress = ClosedHem.PressNote(t)
                    If hemPress <> "" AndAlso Not outcome.Notes.Contains(hemPress) Then outcome.Notes.Add(hemPress)
                    ' Eelpainutus on terav paine: matriitsi koormus terava nurga juures (kataloog).
                    Dim hemLoad = DieCatalogueLoad.CatalogueLoadNote(setup.Die, ClosedHem.PreBendIncluded, probe(180 - ClosedHem.PreBendIncluded).TonsPerMetre)
                    If hemLoad <> "" AndAlso Not outcome.Notes.Contains("Tagasipöörde eelpainutus. " & hemLoad) Then outcome.Notes.Add("Tagasipöörde eelpainutus. " & hemLoad)
                    Continue For
                End If
                If info.IsRolled AndAlso stepCount > 1 Then outcome.Notes.Add(label & ": suure raadiusega (r " & info.Radius.ToString("0.#", CultureInfo.CurrentCulture) & ") osa on arvutatud " & stepCount.ToString(CultureInfo.InvariantCulture) & " sammuna à " & (info.Angle / stepCount).ToString("0.##", CultureInfo.CurrentCulture) & "°; pinnalaotus sõltub sammude arvust. Kontrolli proovitükiga.")
                If info.IsRolled AndAlso stepCount = 1 Then
                    outcome.MachineCheckComplete = False
                    If rolledSteps IsNot Nothing Then outcome.Notes.Add(label & ": nurk on alla 2° ja seda ei saa jagada vähemalt 1° sammudeks.")
                    outcome.Notes.Add(label & ": suure raadiusega (r " & info.Radius.ToString("0.#", CultureInfo.CurrentCulture) & ") valtsitud osa — laotatud k-teguriga " & RolledKFactor.ToString("0.00", CultureInfo.CurrentCulture) & ", pinki ei kontrollitud. Kontrolli proovitükiga.")
                    Continue For
                End If
                Dim calculated = probe(info.Angle / stepCount)
                info.Deduction = calculated.Bends(0).Deduction
                info.Source = BendCalculator.SourceText(calculated.Bends(0).Source)
                Dim verdict = BendCalculator.CheckMachine(calculated, setup, info.Length, info.WorkingSpan)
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
            If outcome.Bends.Any(Function(b) b.IsHem) Then
                If hem.Source = BendSource.Formula Then outcome.Notes.Add("Tagasipöörde mahaarvamine on rusikareegel 0,43·t. Mõõda proovitükk ja lisa painutajate reeglitesse rida tagasipoore (paksus, materjal, vaartus1 = mahaarvamine).")
                outcome.Notes.Add("Tagasipöörde järjekord: painded, mis jäävad kinnipressitud kihi alla või selle lähedale, tee enne kinnipressimist; " &
                    "lamedaks pressimise jõud on ligikaudu 4–5 korda õhkpainutuse jõust — kontrolli tööriista lubatud koormust ja vajadusel pressi osade kaupa.")
            End If
            If outcome.Bends.Any(Function(b) b.IsRolled AndAlso b.Steps > 1) Then
                outcome.Notes.Add("Valtsitud osa graveerimisjooned on iga sammu keskel.")
            End If
            SetFlatLength(outcome)
            ' Lõikefaili kontroll: avad, mis painutamisel venivad (hoiatus, mitte keeld — otsustab painutaja).
            outcome.HoleIssues.AddRange(FlatHoleCheck.Check(outcome.Pattern, t, If(setup.Die Is Nothing, 0, setup.Die.OpeningWidth)))
            Dim edgeWarnings = FlatEdgeCheck.ForPattern(outcome.Pattern, setup)
            If edgeWarnings.Count > 0 Then
                outcome.Notes.AddRange(edgeWarnings)
                outcome.MachineCheckComplete = False
            End If
            outcome.Notes.AddRange(outcome.HoleIssues.Select(Function(issue) issue.Message))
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
