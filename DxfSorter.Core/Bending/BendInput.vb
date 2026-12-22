Imports System.Globalization

Namespace Bending

    ' Painde kontrolli tabeli sisestus (GitHubi ülesanne #5): ühe lahtri kontroll koos parandusjuhisega ja Excelist kleebitud ridade lugemine.
    Public Module BendInput
        ' Ääre pikkuse lahter: Nothing = korras, muidu tekst, mida parandada.
        Public Function CheckLength(text As String) As String
            Dim value As Double
            If String.IsNullOrWhiteSpace(text) Then Return "Sisesta ääre pikkus millimeetrites, nt 50 või 50,5."
            If Not TryNumber(text, value) Then Return "'" & text.Trim() & "' ei ole arv. Sisesta pikkus millimeetrites, nt 50 või 50,5."
            If Not (value > 0) Then Return "Ääre pikkus peab olema nullist suurem."
            If value > 20000 Then Return "Ääre pikkus on liiga suur (üle 20 000 mm)."
            Return Nothing
        End Function

        ' Paindenurga lahter (° sirgest): Nothing = korras.
        Public Function CheckAngle(text As String) As String
            Dim value As Double
            If String.IsNullOrWhiteSpace(text) Then Return "Sisesta paindenurk kraadides sirgest, nt 90."
            If Not TryNumber(text, value) Then Return "'" & text.Trim() & "' ei ole arv. Sisesta nurk kraadides, nt 90 või 45,5."
            If value < 1 OrElse value > 179 Then Return "Nurk peab olema 1…179° (kõrvalekalle sirgest; 90 = täisnurk)."
            Return Nothing
        End Function

        ' Koma ja punkt on mõlemad kümnendkohad; tühikud arvu sees (1 250,5) lubatud.
        Public Function TryNumber(text As String, ByRef value As Double) As Boolean
            Dim clean = If(text, "").Trim().Replace(" ", "").Replace(ChrW(160), "").Replace(","c, "."c)
            Return clean.Length > 0 AndAlso Double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, value) AndAlso Double.IsFinite(value)
        End Function

        ' Lõikelaualt (Excel, tekst): iga rida = äär [nurk] [suund]. Veerud eraldab tabulaator või semikoolon. Nurk puudub → 90; miinusmärgiga
        ' nurk või suund "alla"/"down"/"dn" → alla. Üks rida mitme arvuga ja ilma veergudeta ("50 100 50") = ääred 90° painetega.
        ' Päiserida ja tühjad read jäetakse vahele. Vigane lahter annab FormatException-i koos rea numbriga.
        Public Function ParsePaste(text As String) As List(Of BendFlange)
            Dim flanges As New List(Of BendFlange)
            Dim lines = If(text, "").Replace(ControlChars.CrLf, ControlChars.Lf).Replace(ControlChars.Cr, ControlChars.Lf).Split(ControlChars.Lf).Where(Function(l) l.Trim().Length > 0).ToList()
            If lines.Count = 1 AndAlso Not lines(0).Contains(ControlChars.Tab) AndAlso Not lines(0).Contains(";"c) Then
                For Each length In BendCalculator.ParseSegments(lines(0))
                    Dim problem = CheckLength(length.ToString(CultureInfo.InvariantCulture))
                    If problem IsNot Nothing Then Throw New FormatException(problem)
                    flanges.Add(New BendFlange With {.Length = length})
                Next
                Return flanges
            End If
            Dim number = 0
            For Each line In lines
                number += 1
                Dim cells = line.Split(New Char() {ControlChars.Tab, ";"c}).Select(Function(c) c.Trim()).ToArray()
                Dim length As Double
                If Not TryNumber(cells(0), length) Then
                    ' Päis ("Äär", "Pikkus") ainult esimesel real.
                    If number = 1 AndAlso {"äär", "äär (mm)", "äär mm", "pikkus", "pikkus (mm)", "pikkus mm", "length", "length (mm)"}.Contains(cells(0).ToLowerInvariant()) Then Continue For
                    Throw New FormatException("Kleebitud rida " & number.ToString(CultureInfo.InvariantCulture) & ": '" & cells(0) & "' ei ole ääre pikkus.")
                End If
                Dim problem = CheckLength(cells(0))
                If problem IsNot Nothing Then Throw New FormatException("Kleebitud rida " & number.ToString(CultureInfo.InvariantCulture) & ": " & problem)
                Dim flange As New BendFlange With {.Length = length}
                If cells.Length > 1 AndAlso cells(1).Length > 0 Then
                    Dim angle As Double
                    If Not TryNumber(cells(1), angle) Then Throw New FormatException("Kleebitud rida " & number.ToString(CultureInfo.InvariantCulture) & ": '" & cells(1) & "' ei ole nurk.")
                    Dim absoluteAngle = Math.Abs(angle)
                    If number < lines.Count AndAlso (absoluteAngle < 1 OrElse absoluteAngle > 179) Then
                        Throw New FormatException("Kleebitud rida " & number.ToString(CultureInfo.InvariantCulture) & ": paindenurk peab olema 1…179° (miinusmärgiga alla).")
                    End If
                    If angle < 0 Then flange.Up = False
                    flange.BendAngle = absoluteAngle
                End If
                If cells.Length > 2 AndAlso cells(2).Length > 0 Then
                    Dim direction = cells(2).ToLowerInvariant()
                    If direction.StartsWith("al") OrElse direction.StartsWith("d") OrElse direction = "-" Then flange.Up = False
                End If
                flanges.Add(flange)
            Next
            Return flanges
        End Function
    End Module

    ' Üks painde rida protokollis.
    Public Class BendProtocolRow
        Public Property Number As Integer
        Public Property Angle As Double
        Public Property Up As Boolean
        Public Property Deduction As Double
        Public Property TableDeduction As Double = Double.NaN
        Public Property Source As String = ""
        Public Property Detail As String = ""
        Public Property TonsPerMetre As Double = Double.NaN
        Public Property RequiredTons As Double = Double.NaN
        ' Tööriista lubatud koormus (t/m); NaN, kui Bystronicu andmetes puudub.
        Public Property LimitTonsPerMetre As Double = Double.NaN
        Public Property Allowed As Boolean = True
        Public Property MachineCheckComplete As Boolean = True
        Public Property Overbend As String = ""
    End Class

    ' Paindeprotokoll: painde kaupa nurk, mahaarvamine, allikas ja koormus; tekstina kopeeritav (tabulaatoriga, kleepub Excelisse).
    Public Module BendProtocol
        Public Function Rows(result As FlatResult, setup As BendSetup, bendLengthMm As Double) As List(Of BendProtocolRow)
            Dim list As New List(Of BendProtocolRow)
            If result Is Nothing OrElse setup Is Nothing Then Return list
            Dim limit = Math.Min(If(setup.Die IsNot Nothing AndAlso setup.Die.MaxLoad > 0, setup.Die.MaxLoad, Double.MaxValue), If(setup.Punch IsNot Nothing AndAlso setup.Punch.MaxLoad > 0, setup.Punch.MaxLoad, Double.MaxValue))
            Dim maxTons = PressBrakeMachine.ForceLimit(setup.Machine)
            Dim rules = BendRules.Active
            Dim maxLength = rules.EffectiveLengthLimit(setup.Machine)
            Dim workshopBlocked = rules.Check(setup, result, bendLengthMm, checkGeneralLength:=False).Any(Function(f) f.Blocking) OrElse BendCalculator.DieRefusals(setup).Count > 0
            For i = 0 To result.BendCount - 1
                Dim row As New BendProtocolRow With {.Number = i + 1, .Angle = result.Angles(i), .Up = result.Ups(i), .Deduction = result.Bends(i).Deduction,
                    .Source = BendCalculator.SourceText(result.Bends(i).Source), .Detail = If(result.Bends(i).Detail, ""), .TonsPerMetre = result.TonsPerMetre}
                If result.TableValues IsNot Nothing AndAlso i < result.TableValues.Length AndAlso result.TableValues(i) IsNot Nothing Then row.TableDeduction = result.TableValues(i).Deduction
                If Not Double.IsNaN(result.TonsPerMetre) Then row.RequiredTons = result.TonsPerMetre * bendLengthMm / 1000
                If limit < Double.MaxValue Then row.LimitTonsPerMetre = limit
                Dim sharpest = 180 - row.Angle
                row.MachineCheckComplete = maxLength.HasValue AndAlso Not Double.IsNaN(maxTons) AndAlso Not Double.IsNaN(row.RequiredTons)
                row.Allowed = Not workshopBlocked AndAlso Not (row.RequiredTons > maxTons) AndAlso Not (row.TonsPerMetre > limit) AndAlso
                    (Not maxLength.HasValue OrElse bendLengthMm <= maxLength.GetValueOrDefault()) AndAlso
                    Not (setup.Die IsNot Nothing AndAlso setup.Die.MinBendAngle > 0 AndAlso sharpest < setup.Die.MinBendAngle - 0.01) AndAlso
                    Not (setup.Punch IsNot Nothing AndAlso setup.Punch.MinBendAngle > 0 AndAlso sharpest < setup.Punch.MinBendAngle - 0.01)
                list.Add(row)
            Next
            Return list
        End Function

        Public ReadOnly Headers As String() = {"Paine", "Nurk °", "Suund", "Mahaarv. mm", "Tabelis mm", "Allikas", "Jõud t/m", "Lubatud t/m", "Jõud t", "Ülepainutus", "Lubatud"}

        Public Function Cells(row As BendProtocolRow) As String()
            Dim culture = CultureInfo.CurrentCulture
            Return New String() {row.Number.ToString(culture), row.Angle.ToString("0.##", culture), If(row.Up, "Üles", "Alla"), If(Double.IsNaN(row.Deduction), "", row.Deduction.ToString("0.00", culture)),
                If(Double.IsNaN(row.TableDeduction), "", row.TableDeduction.ToString("0.00", culture)), row.Source,
                If(Double.IsNaN(row.TonsPerMetre), "", row.TonsPerMetre.ToString("0.#", culture)), If(Double.IsNaN(row.LimitTonsPerMetre), "", row.LimitTonsPerMetre.ToString("0.#", culture)),
                If(Double.IsNaN(row.RequiredTons), "", row.RequiredTons.ToString("0.#", culture)), row.Overbend, If(Not row.Allowed, "EI", If(row.MachineCheckComplete, "jah", "osaline"))}
        End Function

        Public Function ToText(rows As IEnumerable(Of BendProtocolRow)) As String
            Dim lines As New List(Of String) From {String.Join(ControlChars.Tab, Headers)}
            lines.AddRange(rows.Select(Function(r) String.Join(ControlChars.Tab, Cells(r))))
            Return String.Join(Environment.NewLine, lines)
        End Function
    End Module

    ' Üks soovitatud tööriistapaar.
    Public Class ToolSuggestion
        Public Property Die As DieTool
        Public Property Punch As PunchTool
        Public Property InTable As Boolean
        Public Property TonsPerMetre As Double
        Public Property LimitTonsPerMetre As Double = Double.NaN
        Public Property RequiredTons As Double
        Public Property FlatLength As Double
        Public Property Note As String = ""
        ' Töökoja statistika (ShopToolStats): matriitsi ja paari osakaal (%) selle materjalipere ja paksuse painetest; 0 = andmed puuduvad.
        Public Property ShopDieShare As Double
        Public Property ShopPairShare As Double
        ' Operaatorite lehed (OperatorToolStats): matriitsi ja paari osakaal (%) selle materjali ja paksuse detailidest; 0 = lehti alla 3.
        Public Property OperatorDieShare As Double
        Public Property OperatorPairShare As Double
    End Class

    ' Soovitud siseraadiusele lähim matriitsi ja templi paar.
    Public Class RadiusChoice
        Public Property Die As DieTool
        Public Property Punch As PunchTool
        Public Property Radius As Double
        Public Property InTable As Boolean
        Public Property DieChanged As Boolean
        Public Property PunchChanged As Boolean
        ' True: saadud raadius erineb soovitust alla 0,05 mm.
        Public Property Exact As Boolean
        Public Property ShopDieShare As Double
        Public Property ShopPairShare As Double
        Public Property OperatorDieShare As Double
        Public Property OperatorPairShare As Double
        ' True: valitud pingi tabelis on selle paari pingis mõõdetud või käsitsi sisestatud rida (materjal, t, nurk).
        Public Property Measured As Boolean
        ' True: matriits on painutajate reegli optimaalne V ja raadius on joonise omast kuni t/2 (joonise avamisel).
        Public Property RuleOpening As Boolean
    End Class

    ' Sobivad matriitsi ja templi paarid valitud pingi ja Bystronicu tööriista piirangute ning
    ' painutajate reeglite järgi (BendRules: keelatud paari ei pakuta).
    ' Järjestus (ANALYYS 30.11.2026 §3.1): töökoja osakaal (matriits, siis paar; ShopToolStats) enne, siis tabelis olev paar, siis V lähim
    ' sihile (töökoja reeglite optimaalne V või 8 × t, alates 3 mm 6 × t), siis suurem koormuse varu. Valtsimistööriistad (R900) jäetakse välja.
    Public Module BendAdvisor
        Private Function PreferredOpening(material As BendMaterial, thickness As Double, machine As String) As Double
            Dim limits = BendRules.Active.OpeningRange(material, thickness, machine)
            Return If(limits.HasValue AndAlso limits.GetValueOrDefault().Optimal > 0,
                limits.GetValueOrDefault().Optimal, ShopToolStats.PreferredOpening(thickness))
        End Function

        Private Function ConsiderOpening(opening As Double, thickness As Double, inTable As Boolean, shopShare As Double,
                                         limits As (Min As Double, Optimal As Double, Max As Double)?) As Boolean
            If inTable OrElse shopShare > 0 OrElse (opening >= 5 * thickness AndAlso opening <= 14 * thickness) Then Return True
            If Not limits.HasValue Then Return False
            Return opening >= limits.Value.Min - 0.001 AndAlso opening <= limits.Value.Max + 0.001
        End Function

        ' Soovituse märkuse algus: "töökojas 69 % (paar 57 %); ".
        Public Function ShopNote(dieShare As Double, pairShare As Double) As String
            If Not (dieShare > 0) Then Return ""
            Return "töökojas " & dieShare.ToString("0", CultureInfo.CurrentCulture) & " %" & If(pairShare > 0 AndAlso pairShare < dieShare - 0.5, " (paar " & pairShare.ToString("0", CultureInfo.CurrentCulture) & " %)", "") & "; "
        End Function

        ' Soovituse märkuse osa: "operaatori lehtedel 67 % (paar 33 %); ".
        Public Function OperatorSheetNote(dieShare As Double, pairShare As Double) As String
            If Not (dieShare > 0) Then Return ""
            Return "operaatori lehtedel " & dieShare.ToString("0", CultureInfo.CurrentCulture) & " %" & If(pairShare > 0 AndAlso pairShare < dieShare - 0.5, " (paar " & pairShare.ToString("0", CultureInfo.CurrentCulture) & " %)", "") & "; "
        End Function

        Public Function AlternativeSetups(data As BystronicData, selected As BendSetup) As IEnumerable(Of BendSetup)
            Dim shop = ShopToolStats.Active
            Dim sheets = OperatorToolStats.Active
            Dim target = PreferredOpening(selected.Material, selected.Thickness, selected.Machine)
            Return From die In data.Dies
                   From punch In data.Punches
                   Where Not (die Is selected.Die AndAlso punch Is selected.Punch) AndAlso
                       Not punch.Name.StartsWith("R900", StringComparison.OrdinalIgnoreCase)
                   Order By sheets.DieShare(selected.Material, selected.Thickness, die) Descending,
                       sheets.PairShare(selected.Material, selected.Thickness, die, punch) Descending,
                       shop.DieShare(selected.Material, selected.Thickness, die) Descending,
                       shop.PairShare(selected.Material, selected.Thickness, die, punch) Descending, Math.Abs(die.OpeningWidth - target)
                   Select New BendSetup With {.Material = selected.Material, .Thickness = selected.Thickness, .Machine = selected.Machine, .Die = die, .Punch = punch}
        End Function

        Public Function Suggest(data As BystronicData, material As BendMaterial, thickness As Double, flanges As IList(Of BendFlange), mode As DimensionMode, bendLengthMm As Double, Optional maxCount As Integer = 8, Optional machine As String = "", Optional verified As VerifiedBends = Nothing) As List(Of ToolSuggestion)
            Dim found As New List(Of ToolSuggestion)
            If data Is Nothing OrElse material Is Nothing OrElse Not (thickness > 0) OrElse flanges Is Nothing OrElse flanges.Count < 2 OrElse maxCount <= 0 Then Return found
            Dim shop = ShopToolStats.Active
            Dim sheets = OperatorToolStats.Active
            Dim limits = BendRules.Active.OpeningRange(material, thickness, machine)
            For Each die In data.Dies
                ' Ka väljaspool üldist V-vahemikku arvestatakse tegelikke töökoja valikuid ja tabelit.
                Dim dieInTable = material.Tables.Any(Function(x) BystronicData.Same(x.DieWidth, die.OpeningWidth) AndAlso BystronicData.Same(x.Thickness, thickness, 0.001))
                Dim dieShare = shop.DieShare(material, thickness, die)
                Dim sheetDieShare = sheets.DieShare(material, thickness, die)
                If Not ConsiderOpening(die.OpeningWidth, thickness, dieInTable, Math.Max(dieShare, sheetDieShare), limits) Then Continue For
                For Each punch In data.Punches
                    If punch.Name.StartsWith("R900", StringComparison.OrdinalIgnoreCase) Then Continue For
                    Dim setup As New BendSetup With {.Material = material, .Thickness = thickness, .Die = die, .Punch = punch, .Machine = machine}
                    If BendCalculator.Validate(flanges, setup) IsNot Nothing Then Continue For
                    Dim result As FlatResult
                    Try
                        result = BendCalculator.Calculate(flanges, mode, setup, verified)
                    Catch ex As FormatException
                        Continue For
                    End Try
                    Dim verdict = BendCalculator.CheckMachine(result, setup, bendLengthMm)
                    If Not verdict.CanBend OrElse Double.IsNaN(result.TonsPerMetre) Then Continue For
                    Dim limit = Math.Min(If(die.MaxLoad > 0, die.MaxLoad, Double.MaxValue), If(punch.MaxLoad > 0, punch.MaxLoad, Double.MaxValue))
                    Dim pairInTable = dieInTable AndAlso material.Tables.Any(Function(x) BystronicData.Same(x.DieWidth, die.OpeningWidth) AndAlso BystronicData.Same(x.Thickness, thickness, 0.001) AndAlso BystronicData.Same(x.PunchRadius, punch.Radius))
                    Dim pairShare = shop.PairShare(material, thickness, die, punch)
                    Dim sheetPairShare = sheets.PairShare(material, thickness, die, punch)
                    found.Add(New ToolSuggestion With {.OperatorDieShare = sheetDieShare, .OperatorPairShare = sheetPairShare,.Die = die, .Punch = punch, .InTable = pairInTable, .TonsPerMetre = result.TonsPerMetre, .RequiredTons = verdict.RequiredTons, .FlatLength = result.FlatLength,
                        .LimitTonsPerMetre = If(limit < Double.MaxValue, limit, Double.NaN), .ShopDieShare = dieShare, .ShopPairShare = pairShare,
                        .Note = If(verdict.IsComplete, "", "pingi kontroll osaline; ") & ShopNote(dieShare, pairShare) & OperatorSheetNote(sheetDieShare, sheetPairShare) & String.Join(", ", result.Bends.Select(Function(b) BendCalculator.SourceText(b.Source)).Distinct())})
                Next
            Next
            ' Sama matriitsi kohta jäetakse kuni kaks templit, et nimekiri ei oleks ühe V kordus.
            Dim targetV = PreferredOpening(material, thickness, machine)
            ' 1.13.31: operaatorite lehtede valik (käsitsi kirjutatud tööriistad) enne BySofti arhiivi osakaalu.
            Dim ranked = found.OrderByDescending(Function(s) s.OperatorDieShare).ThenByDescending(Function(s) s.OperatorPairShare).
                ThenByDescending(Function(s) s.ShopDieShare).ThenByDescending(Function(s) s.ShopPairShare).ThenByDescending(Function(s) s.InTable).ThenBy(Function(s) Math.Abs(s.Die.OpeningWidth - targetV)).ThenBy(Function(s) s.Die.LastChoice).
                ThenBy(Function(s) If(Double.IsNaN(s.LimitTonsPerMetre), 0, s.TonsPerMetre / s.LimitTonsPerMetre)).ThenBy(Function(s) s.Die.Name, StringComparer.Ordinal).ThenBy(Function(s) s.Punch.Name, StringComparer.Ordinal).ToList()
            Dim picked As New List(Of ToolSuggestion)
            For Each suggestion In ranked
                If picked.Where(Function(p) p.Die Is suggestion.Die).Count() >= 2 Then Continue For
                picked.Add(suggestion)
                If picked.Count >= maxCount Then Exit For
            Next
            Return picked
        End Function

        ' Siseraadius, mille arvutus selle paariga annab (õhkpainutus: loomulik raadius V järgi, kuid mitte alla templi raadiuse; tabeli reeglid kaasa arvatud).
        Public Function RadiusOf(material As BendMaterial, thickness As Double, die As DieTool, punch As PunchTool, Optional machine As String = "",
                                 Optional bendAngle As Double = 90) As Double
            If material Is Nothing OrElse die Is Nothing OrElse punch Is Nothing OrElse Not (thickness > 0) Then Return Double.NaN
            Dim setup As New BendSetup With {.Material = material, .Thickness = thickness, .Die = die, .Punch = punch, .Machine = machine}
            Dim probe = New BendFlange() {New BendFlange With {.Length = 500, .BendAngle = bendAngle}, New BendFlange With {.Length = 500}}
            Try
                If BendCalculator.Validate(probe, setup) IsNot Nothing Then Return Double.NaN
                Return BendCalculator.ToolRadius(setup, bendAngle)
            Catch ex As FormatException
                Return Double.NaN
            End Try
        End Function

        ' Tööriistad soovitud siseraadiuse järgi. Praegune paar jääb, kui see juba annab soovitud raadiuse (±0,05 mm).
        ' Muidu valitakse lähima raadiusega paar; võrdsete seast eelistatakse sama matriitsi, töökoja osakaalu, tabelis olevat paari ja siht-V-d.
        ' Valtsimistööriistu (R900) ei pakuta.
        ' Raadiustempel peab matriitsi mahtuma: V ≥ 2 × (templi raadius + paksus) (rusikareegel); kitsamat paari pakutakse ainult siis, kui muud ei ole.
        ' Nothing, kui ühtegi paari ei saa arvutada.
        Public Function ForRadius(data As BystronicData, material As BendMaterial, thickness As Double, target As Double, currentDie As DieTool,
                                  currentPunch As PunchTool, Optional machine As String = "", Optional bendAngle As Double = 90) As RadiusChoice
            If data Is Nothing OrElse material Is Nothing OrElse Not (thickness > 0) OrElse Not (target > 0) Then Return Nothing
            Dim nowRadius = RadiusOf(material, thickness, currentDie, currentPunch, machine, bendAngle)
            Dim rules = BendRules.Active
            Dim currentSetup As New BendSetup With {.Material = material, .Thickness = thickness, .Die = currentDie, .Punch = currentPunch, .Machine = machine}
            If Not Double.IsNaN(nowRadius) AndAlso Math.Abs(nowRadius - target) < 0.05 AndAlso Not rules.IsForbidden(currentSetup) Then
                Return New RadiusChoice With {.Die = currentDie, .Punch = currentPunch, .Radius = nowRadius, .Exact = True}
            End If
            Return RadiusChoices(data, material, thickness, target, currentDie, currentPunch, machine, bendAngle:=bendAngle).FirstOrDefault()
        End Function

        Public Function RadiusChoices(data As BystronicData, material As BendMaterial, thickness As Double, target As Double, currentDie As DieTool,
                                      currentPunch As PunchTool, machine As String, Optional rankByExactDistance As Boolean = False,
                                      Optional bendAngle As Double = 90, Optional fromDrawing As Boolean = False) As IEnumerable(Of RadiusChoice)
            If data Is Nothing OrElse material Is Nothing OrElse Not (thickness > 0) OrElse Not (target > 0) Then Return Enumerable.Empty(Of RadiusChoice)()
            Dim rules = BendRules.Active
            Dim found As New List(Of RadiusChoice)
            Dim shop = ShopToolStats.Active
            Dim sheets = OperatorToolStats.Active
            Dim limits = rules.OpeningRange(material, thickness, machine)
            For Each die In data.Dies
                Dim dieInTable = material.Tables.Any(Function(x) BystronicData.Same(x.DieWidth, die.OpeningWidth) AndAlso BystronicData.Same(x.Thickness, thickness, 0.001))
                Dim dieShare = shop.DieShare(material, thickness, die)
                Dim sheetDieShare = sheets.DieShare(material, thickness, die)
                If Not ConsiderOpening(die.OpeningWidth, thickness, dieInTable, Math.Max(dieShare, sheetDieShare), limits) Then Continue For
                For Each punch In data.Punches
                    If punch.Name.StartsWith("R900", StringComparison.OrdinalIgnoreCase) Then Continue For
                    Dim candidate As New BendSetup With {.Material = material, .Thickness = thickness, .Die = die, .Punch = punch, .Machine = machine}
                    If rules.IsForbidden(candidate) Then Continue For
                    Dim radius = RadiusOf(material, thickness, die, punch, machine, bendAngle)
                    If Double.IsNaN(radius) Then Continue For
                    found.Add(New RadiusChoice With {.Die = die, .Punch = punch, .Radius = radius, .Exact = Math.Abs(radius - target) < 0.05,
                        .ShopDieShare = dieShare, .ShopPairShare = shop.PairShare(material, thickness, die, punch),
                        .OperatorDieShare = sheetDieShare, .OperatorPairShare = sheets.PairShare(material, thickness, die, punch),
                        .InTable = dieInTable AndAlso material.Tables.Any(Function(x) BystronicData.Same(x.DieWidth, die.OpeningWidth) AndAlso BystronicData.Same(x.Thickness, thickness, 0.001) AndAlso BystronicData.Same(x.PunchRadius, punch.Radius)),
                        .DieChanged = currentDie Is Nothing OrElse die.Name <> currentDie.Name, .PunchChanged = currentPunch Is Nothing OrElse punch.Name <> currentPunch.Name})
                Next
            Next
            Dim targetV = PreferredOpening(material, thickness, machine)
            ' Joonise avamisel (fromDrawing) on eelmise töö tööriist juhuslik: seda ei eelistata. Painutaja valik (S355 t8 võrdlus 08.12.2026):
            ' pingis mõõdetud paar (pingi tabeli rida liigiga "mõõdetud" või käsitsi sisestatud), kui selle siseraadius on joonise omast kuni t/2,
            ' sest selle pinnalaotus on teada; muidu lähim raadius, sama raadiuse korral töökoja tavalisem matriits ja joonise raadiusele lähim tempel.
            ' Painutajate reegli optimaalne V (painutus_reeglid.csv, tüüp V; t8 → V80, kasutaja otsus 08.12.2026): kui selle matriitsiga paar annab
            ' joonise raadiusest kuni t/2 erineva siseraadiuse ja templi raadius on joonise omast kuni t/2, valitakse see enne täpsemat raadiust
            ' teise matriitsiga (076152: V80 + R10 nagu operaatoril, mitte V50 + R10).
            If fromDrawing Then
                Dim ruleOptimal = If(limits.HasValue, limits.GetValueOrDefault().Optimal, 0.0)
                For Each choice In found
                    Dim row = PressTable.Find(machine, material.Name, thickness, choice.Die.OpeningWidth, choice.Die.OpeningRadius, choice.Punch.Radius, bendAngle)
                    choice.Measured = row IsNot Nothing AndAlso (row.IsCustom OrElse String.Equals(row.Kind, PressTable.MeasuredKind, StringComparison.OrdinalIgnoreCase))
                    choice.RuleOpening = ruleOptimal > 0 AndAlso BystronicData.Same(choice.Die.OpeningWidth, ruleOptimal) AndAlso
                        Math.Abs(choice.Radius - target) <= thickness / 2 + 0.001 AndAlso Math.Abs(choice.Punch.Radius - target) <= thickness / 2 + 0.001
                Next
                Return found.OrderBy(Function(c) If(c.Die.OpeningWidth < 2 * (c.Punch.Radius + thickness) - 0.001, 1, 0)).
                    ThenBy(Function(c) If(c.Measured AndAlso Math.Abs(c.Radius - target) <= thickness / 2 + 0.001, 0, 1)).
                    ThenBy(Function(c) If(c.RuleOpening, 0, 1)).ThenBy(Function(c) Math.Round(Math.Abs(c.Radius - target) / 0.05)).
                    ThenByDescending(Function(c) c.OperatorDieShare).ThenByDescending(Function(c) c.ShopDieShare).ThenBy(Function(c) Math.Round(Math.Abs(c.Punch.Radius - target) / 0.05)).
                    ThenByDescending(Function(c) c.OperatorPairShare).ThenByDescending(Function(c) c.ShopPairShare).
                    ThenByDescending(Function(c) c.InTable).ThenBy(Function(c) Math.Abs(c.Die.OpeningWidth - targetV)).ThenBy(Function(c) c.Punch.Radius).
                    ThenBy(Function(c) c.Die.LastChoice).ThenBy(Function(c) c.Die.Name, StringComparer.Ordinal).ThenBy(Function(c) c.Punch.Name, StringComparer.Ordinal)
            End If
            Return found.OrderBy(Function(c) If(c.Die.OpeningWidth < 2 * (c.Punch.Radius + thickness) - 0.001, 1, 0)).ThenBy(Function(c) If(rankByExactDistance, Math.Abs(c.Radius - target), Math.Round(Math.Abs(c.Radius - target) / 0.05))).ThenBy(Function(c) If(c.DieChanged, 1, 0)).
                ThenByDescending(Function(c) c.OperatorDieShare).ThenByDescending(Function(c) c.OperatorPairShare).
                ThenByDescending(Function(c) c.ShopDieShare).ThenByDescending(Function(c) c.ShopPairShare).ThenByDescending(Function(c) c.InTable).
                ThenBy(Function(c) Math.Abs(c.Die.OpeningWidth - targetV)).ThenBy(Function(c) If(c.PunchChanged, 1, 0)).ThenBy(Function(c) c.Punch.Radius).
                ThenBy(Function(c) c.Die.LastChoice).ThenBy(Function(c) c.Die.Name, StringComparer.Ordinal).ThenBy(Function(c) c.Punch.Name, StringComparer.Ordinal)
        End Function
    End Module

    ' Painde kontrolli akna meelespeetavad seaded (asukoht, suurus, viimane töökaust, vaated). Fail: võti=väärtus ridadena.
    Public Class BendWindowSettings
        Public Property Left As Integer = Integer.MinValue
        Public Property Top As Integer = Integer.MinValue
        Public Property Width As Integer
        Public Property Height As Integer
        Public Property Maximized As Boolean
        Public Property SideBySide As Boolean = True
        Public Property DetailsOpen As Boolean
        Public Property ShowHelpTexts As Boolean
        Public Property LastFolder As String = ""
        Public Property ExportFolder As String = ""
        ' Viimati valitud painutuspink (PressBrakeMachine.MachineNames).
        Public Property Machine As String = ""

        Public ReadOnly Property HasBounds As Boolean
            Get
                Return Left <> Integer.MinValue AndAlso Top <> Integer.MinValue AndAlso Width >= 600 AndAlso Height >= 400
            End Get
        End Property

        Public Function ToText() As String
            Return String.Join(Environment.NewLine, New String() {"left=" & Left.ToString(CultureInfo.InvariantCulture), "top=" & Top.ToString(CultureInfo.InvariantCulture), "width=" & Width.ToString(CultureInfo.InvariantCulture),
                "height=" & Height.ToString(CultureInfo.InvariantCulture), "maximized=" & If(Maximized, "1", "0"), "sidebyside=" & If(SideBySide, "1", "0"), "details=" & If(DetailsOpen, "1", "0"), "showhelp=" & If(ShowHelpTexts, "1", "0"), "folder=" & If(LastFolder, ""),
                "exportfolder=" & If(ExportFolder, ""), "machine=" & If(Machine, "")})
        End Function

        ' Vigane või puuduv rida jätab vaikeväärtuse; kunagi ei viska.
        Public Shared Function Parse(text As String) As BendWindowSettings
            Dim settings As New BendWindowSettings
            For Each line In If(text, "").Split(New Char() {ControlChars.Cr, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
                Dim split = line.IndexOf("="c)
                If split <= 0 Then Continue For
                Dim key = line.Substring(0, split).Trim().ToLowerInvariant(), value = line.Substring(split + 1).Trim()
                Dim number As Integer
                Dim isNumber = Integer.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, number)
                Select Case key
                    Case "left" : If isNumber Then settings.Left = number
                    Case "top" : If isNumber Then settings.Top = number
                    Case "width" : If isNumber Then settings.Width = number
                    Case "height" : If isNumber Then settings.Height = number
                    Case "maximized" : settings.Maximized = value = "1"
                    Case "sidebyside" : settings.SideBySide = value <> "0"
                    Case "details" : settings.DetailsOpen = value = "1"
                    Case "showhelp" : settings.ShowHelpTexts = value = "1"
                    Case "folder" : settings.LastFolder = value
                    Case "exportfolder" : settings.ExportFolder = value
                    Case "machine" : settings.Machine = value
                End Select
            Next
            Return settings
        End Function

        Public Shared Function Load(fileName As String) As BendWindowSettings
            Try
                If IO.File.Exists(fileName) Then Return Parse(IO.File.ReadAllText(fileName))
            Catch ex As IO.IOException
            Catch ex As UnauthorizedAccessException
            End Try
            Return New BendWindowSettings
        End Function

        Public Sub Save(fileName As String)
            Try
                IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(fileName))
                IO.File.WriteAllText(fileName, ToText())
            Catch ex As IO.IOException
            Catch ex As UnauthorizedAccessException
            End Try
        End Sub
    End Class
End Namespace
