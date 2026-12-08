Imports DxfSorter.Bending

' Avamisel valitakse tööriistad joonise järgi (kasutaja otsus 08.12.2026): STEP-i ja külgvaate siseraadiusele lähim lubatud paar
' (painutajate reegli optimaalne V, kui raadius jääb t/2 piiresse; sama raadiuse korral töökoja tavalisem matriits ja joonise raadiusele lähim tempel; eelmise töö tööriistu ei eelistata),
' lahtilaotuse DXF-ile (raadiust pole) töökoja tavaline paar. Lõike-DXF salvestatakse endiselt nupust, et tulemust saaks enne vaadata.
Partial Friend Class BendCheckForm

    ''' <summary>Joonise siseraadius 0,1 mm täpsusega: kõige sagedasem; mitme erineva korral märkus.</summary>
    Private Shared Function DrawingRadius(radii As IEnumerable(Of Double), ByRef note As String) As Double
        note = Nothing
        Dim valid = If(radii, Enumerable.Empty(Of Double)()).Where(Function(r) Double.IsFinite(r) AndAlso r > 0).Select(Function(r) Math.Round(r, 1)).ToList()
        If valid.Count = 0 Then Return Double.NaN
        Dim groups = valid.GroupBy(Function(r) r).OrderByDescending(Function(g) g.Count()).ThenBy(Function(g) g.Key).ToList()
        If groups.Count > 1 Then
            note = "Joonisel on eri siseraadiusi (" & String.Join(" / ", groups.Select(Function(g) Fmt(g.Key))) & " mm); tööriistad valiti kõige sagedama järgi."
        End If
        Return groups(0).Key
    End Function

    ''' <summary>Joonise siseraadiusele lähim paar, mis selle detailiga pingil läbib (sama järjestus mis raadiuse lahtril).</summary>
    Private Sub AutoSelectToolsForRadius(radii As IEnumerable(Of Double), fileName As String)
        If bystronic Is Nothing Then Return
        Dim mixedNote As String = Nothing
        Dim target = DrawingRadius(radii, mixedNote)
        If Double.IsNaN(target) Then Return
        RecalculateNow()
        Dim match = FindToolsForRadius(target, CurrentSetupFromInputs(), fromDrawing:=True)
        Dim message As String
        If match.Pair Is Nothing Then
            message = "Joonise siseraadiusele " & Fmt(target) & " mm ei leitud selle materjali, paksuse ja pingiga sobivat tööriistapaari; tööriistad jäid samaks."
        Else
            SelectTools(match.Pair.Die, match.Pair.Punch)
            RecalculateNow()
            message = "Tööriistad valiti joonise siseraadiuse " & Fmt(target) & " mm järgi: " & match.Pair.Die.Name.Trim() & " + " & match.Pair.Punch.Name.Trim() &
                ", siseraadius " & Fmt(match.Pair.Radius) & " mm." &
                If(match.Pair.Measured, " Paar on " & If(String.IsNullOrWhiteSpace(CurrentSetupFromInputs().Machine), PressBrakeMachine.Xpert320Name, CurrentSetupFromInputs().Machine) & " pingis mõõdetud: pinnalaotus on teada." &
                    If(match.Pair.Exact, "", " Joonise raadiusest erineb " & Fmt(Math.Abs(match.Pair.Radius - target)) & " mm."),
                    If(match.Pair.Exact, "", If(match.Pair.RuleOpening,
                        " Matriits painutajate reegli järgi (paksusele " & Fmt(CurrentSetupFromInputs().Thickness) & " mm optimaalne V" & Fmt(match.Pair.Die.OpeningWidth) & "): siseraadius erineb joonise omast " & Fmt(Math.Abs(match.Pair.Radius - target)) & " mm.",
                        " Täpselt seda raadiust meie tööriistadega ei saa: see on lähim.")) &
                    If(match.Pair.InTable, "", " Paari Bystronicu tabelis ei ole: kontrolli proovipaindega."))
        End If
        If mixedNote IsNot Nothing Then message &= " " & mixedNote
        stepLabel.Text &= Environment.NewLine & message
        Diagnostics.EventInfo("Painde kontroll: automaatne tööriistavalik", message, fileName)
    End Sub

    ''' <summary>
    ''' Lahtilaotuse DXF-is raadiust ei ole: valitakse paar, mida töökoda selle materjali ja paksusega enim kasutab
    ''' (BendAdvisor.Suggest järjestus, ainult pingil läbivad paarid). Tagastab märkuse kasutajale.
    ''' </summary>
    Private Function AutoSelectShopTools(strips As Double(), bendLength As Double, fileName As String) As String
        If bystronic Is Nothing Then Return ""
        Dim setup = CurrentSetupFromInputs()
        Dim flanges = strips.Select(Function(length) New BendFlange With {.Length = length, .BendAngle = 90, .Up = True}).ToList()
        Dim span = Math.Min(Math.Max(bendLength, CDbl(partWidthBox.Minimum)), CDbl(partWidthBox.Maximum))
        Dim best = BendAdvisor.Suggest(bystronic, setup.Material, setup.Thickness, flanges, DimensionMode.Outer, span, 1, setup.Machine, verified).FirstOrDefault()
        Dim message As String
        If best Is Nothing Then
            message = "DXF-is siseraadiust ei ole ja selle materjali ning paksusega sobivat paari ei leitud; tööriistad jäid samaks."
        Else
            SelectTools(best.Die, best.Punch)
            Dim radius = BendAdvisor.RadiusOf(setup.Material, setup.Thickness, best.Die, best.Punch, setup.Machine)
            message = "DXF-is siseraadiust ei ole: valiti " & If(best.ShopDieShare > 0, "töökoja tavaline paar", "soovitatud paar") & " " &
                best.Die.Name.Trim() & " + " & best.Punch.Name.Trim() & If(Double.IsNaN(radius), "", " (siseraadius " & Fmt(radius) & " mm)") &
                ". Kui joonisel on muu raadius, sisesta see raadiuse lahtrisse."
        End If
        Diagnostics.EventInfo("Painde kontroll: automaatne tööriistavalik", message, fileName)
        Return message
    End Function
End Class
