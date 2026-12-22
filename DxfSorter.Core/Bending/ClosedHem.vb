Imports System.Globalization

Namespace Bending

    ''' <summary>Kinnipressitud tagasipööre (180°, siseraadius ≈ 0): eelpainutus teravnurga matriitsis ja templiga, siis lamedaks
    ''' pressimine (nt V900 + R900). 180° juures virtuaalset teravnurka ei ole, seepärast mõõdetakse ääred voldi välispinnani:
    ''' PL = A + B − D, kus A ja B on välismõõdud voldi välispinnani ja D on tagasipöörde mahaarvamine.
    ''' D tuleb painutajate reeglist "tagasipoore" (mõõdetud proovitükilt), muidu rusikareegel 0,43·t (k = 0,5 ja ri = 0 annab
    ''' 2t − π·t/2 = 0,43·t). Pressimise jõudu ja tööriista paksuse piiri näitab PressNote
    ''' (kataloogi järgi, hoiatus).</summary>
    Public Module ClosedHem
        ''' <summary>Paine alates sellest nurgast (kõrvalekalle sirgest) on tagasipööre.</summary>
        Public Const MinAngle As Double = 179.5
        Public Const DefaultFactor As Double = 0.43
        ''' <summary>Eelpainutuse suurim sisenurk (°): matriits ja tempel peavad lubama vähemalt nii teravat nurka.</summary>
        Public Const PreBendIncluded As Double = 35

        Public Function IsHem(bendAngle As Double) As Boolean
            Return bendAngle >= MinAngle
        End Function

        ''' <summary>Välistagasilöök voldi välispinnani: ri + t (tavalisel painel (ri + t)·tan(β/2)).</summary>
        Public Function OuterSetback(innerRadius As Double, thickness As Double) As Double
            Return Math.Max(innerRadius, 0) + thickness
        End Function

        ''' <summary>Tagasipöörde mahaarvamine välismõõtudest voldi välispinnani: painutajate reegel, muidu 0,43·t.</summary>
        Public Function Deduction(setup As BendSetup, Optional rules As BendRules = Nothing) As BendValue
            Dim t = setup.Thickness
            Dim rule = If(rules, BendRules.Active).HemDeduction(setup)
            If rule IsNot Nothing Then
                Return New BendValue With {.Deduction = rule.Value1, .Source = BendSource.VerifiedRecords, .BendAngle = 180,
                    .Detail = "painutajate reegel tagasipoore " & rule.Value1.ToString("0.##", CultureInfo.CurrentCulture) & " mm" & If(rule.Note = "", "", " · " & rule.Note)}
            End If
            Return New BendValue With {.Deduction = DefaultFactor * t, .Source = BendSource.Formula, .BendAngle = 180,
                .Detail = "rusikareegel 0,43·t"}
        End Function

        ''' <summary>Laotuse riba laius tagasipöörde kohal (Unfolder): 2(ri + t) − D.</summary>
        Public Function Allowance(setup As BendSetup, innerRadius As Double, Optional rules As BendRules = Nothing) As Double
            Return 2 * OuterSetback(innerRadius, setup.Thickness) - Deduction(setup, rules).Deduction
        End Function

        ' Bystronic RF-A kataloog, P900 + V900: paksus → lamedaks pressimise jõud (t/m, must teras); tööriist lubab 50 t/m.
        Private ReadOnly FlattenForce As Double(,) = {{0.6, 32}, {0.8, 34}, {1.0, 36}, {1.2, 46}, {1.6, 48}, {2.0, 52}}
        Public Const FlattenToolLimit As Double = 50
        ' Meie V900-08 ja R900.08 on nina laiusega B = 8 mm: kataloogi järgi kuni 1,5 mm lehele.
        Public Const HemToolMaxThickness As Double = 1.5

        ''' <summary>Lamedaks pressimise hoiatus lehe paksuse järgi.</summary>
        Public Function PressNote(thickness As Double) As String
            If Not (thickness > 0) Then Return ""
            Dim culture = CultureInfo.CurrentCulture
            Dim force = Double.NaN
            For i = 0 To FlattenForce.GetLength(0) - 1
                If thickness <= FlattenForce(i, 0) + 0.001 Then force = FlattenForce(i, 1) : Exit For
            Next
            Dim text = "Kataloog (P900/V900): lamedaks pressimine "
            If Double.IsNaN(force) Then
                text &= "t = " & thickness.ToString("0.##", culture) & " mm lehele on üle tabeli (lõpeb 2 mm juures, 52 t/m)"
            Else
                text &= "≈ " & force.ToString("0", culture) & " t/m mustal terasel (roostevabal rohkem)"
            End If
            text &= "; tööriist lubab " & FlattenToolLimit.ToString("0", culture) & " t/m."
            If thickness > HemToolMaxThickness + 0.001 Then
                text &= " HOIATUS: meie B = 8 mm tööriist (V900-08) on ette nähtud kuni 1,5 mm lehele; t = " &
                    thickness.ToString("0.##", culture) & " mm vajab laiema ninaga tööriista või pingimehe otsust."
            End If
            Return text
        End Function

        ''' <summary>Märkus, kui valitud tööriistad ei saa tagasipööret eelpainutada (sisenurk üle 35°).</summary>
        Public Function PreBendProblem(setup As BendSetup) As String
            Dim sharpest = Math.Max(If(setup.Die IsNot Nothing AndAlso setup.Die.MinBendAngle > 0, setup.Die.MinBendAngle, 0),
                                    If(setup.Punch IsNot Nothing AndAlso setup.Punch.MinBendAngle > 0, setup.Punch.MinBendAngle, 0))
            If sharpest <= PreBendIncluded + 0.01 Then Return ""
            Return "valitud tööriistad lubavad sisenurka alates " & sharpest.ToString("0.#", CultureInfo.CurrentCulture) &
                "°; eelpainutuseks on vaja teravnurga matriitsi ja templit (sisenurk ≤ " & PreBendIncluded.ToString("0", CultureInfo.InvariantCulture) & "°, nt V..-30 ja P05)."
        End Function
    End Module
End Namespace
